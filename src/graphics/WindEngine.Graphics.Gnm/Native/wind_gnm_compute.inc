// Included by wind_gnm.c. Compute and graphics share the graphics queue and
// the same bounded EOP wait. Each dispatch retires before its bindings return.
int wind_gnm_create_buffer(WindGnm *g, int byte_count, WindGnmBuffer **result)
{
    if (!g || !result || byte_count <= 0 || byte_count % 4)
        return INVALID_ARGUMENT;
    *result = NULL;
    if (g->error)
        return g->error;
    WindGnmBuffer *buffer = calloc(1, sizeof(*buffer));
    if (!buffer)
        return OUT_OF_MEMORY;
    int status = allocate(&buffer->memory, byte_count);
    if (status)
    {
        free(buffer);
        return status;
    }
    memset(buffer->memory.base, 0, (size_t)byte_count);
    buffer->owner = g;
    buffer->bytes = byte_count;
    buffer->next = g->buffers;
    g->buffers = buffer;
    *result = buffer;
    return 0;
}

static int descriptor_words(uint32_t layout)
{
    int size = 0;
    for (; layout; layout >>= 4)
    {
        unsigned kind = layout & 15;
        if (kind > WIND_GNM_RW_IMAGE)
            return 0;
        if (kind)
            size += kind == WIND_GNM_RW_IMAGE ? 8 : 4;
    }
    return size <= 16 ? size : 0;
}

int wind_gnm_create_compute(WindGnm *g, const void *program, int byte_count, WindGnmBuffer **result)
{
    if (!g || !result || !program || byte_count < 32 + 44 || byte_count > 32 + PAGE)
        return INVALID_ARGUMENT;
    *result = NULL;
    const uint8_t *header = program, *code = header + 32, *footer = header + byte_count - 28;
    uint32_t resource = word(header + 4), size = word(header + 8), layout = word(header + 12);
    uint32_t x = word(header + 16), y = word(header + 20), z = word(header + 24);
    if (memcmp(header, "GCS1", 4) || resource > 0x3ff || size != (uint32_t)(byte_count - 32) ||
        !descriptor_words(layout) || !x || !y || !z || x > 1024 || y > 1024 || z > 64 || x * y * z > 1024 ||
        word(header + 28) || word(code) != 0xbeeb03ffu || word(code + 4) != (size - 36) / 8 ||
        (size - 36) % 8 || memcmp(footer, "OrbShdr", 7) || footer[7] != 7 ||
        word(footer + 8) != (((size - 28) << 8) | (4u << 2) | 1u))
        return INVALID_ARGUMENT;
    int status = wind_gnm_create_buffer(g, (int)size, result);
    if (status)
        return status;
    WindGnmBuffer *cs = *result;
    memcpy(cs->memory.base, code, size);
    cs->resources = resource;
    cs->layout = layout;
    cs->x = x;
    cs->y = y;
    cs->z = z;
    return 0;
}

int wind_gnm_free_buffer(WindGnm *g, WindGnmBuffer *buffer)
{
    if (!g || !buffer)
        return INVALID_ARGUMENT;
    if (g->in_flight)
        return GPU_TIMEOUT;
    WindGnmBuffer **slot = &g->buffers;
    while (*slot && *slot != buffer)
        slot = &(*slot)->next;
    if (!*slot)
        return INVALID_ARGUMENT;
    int status = release(&buffer->memory);
    *slot = buffer->next;
    free(buffer);
    return status;
}

int wind_gnm_transfer_buffer(WindGnm *g, WindGnmBuffer *buffer, void *data, int byte_count, int write)
{
    if (!g || !buffer || buffer->owner != g || buffer->layout || !data || buffer->bytes != byte_count)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (write)
        memcpy(buffer->memory.base, data, (size_t)byte_count);
    else
        memcpy(data, buffer->memory.base, (size_t)byte_count);
    return 0;
}

int wind_gnm_dispatch(WindGnm *g, WindGnmBuffer *cs, const WindGnmBinding *bindings, int count,
                      uint32_t x, uint32_t y, uint32_t z)
{
    if (!g || !cs || cs->owner != g || !cs->layout || !bindings || count < 1 || count > 4 ||
        !x || !y || !z || x > 65535 || y > 65535 || z > 65535)
        return INVALID_ARGUMENT;
    uint32_t user[16] = {0}, remaining = cs->layout;
    for (int i = 0; i < count; ++i)
    {
        unsigned slot = bindings[i].slot, kind = bindings[i].kind;
        void *resource = bindings[i].resource;
        if (slot >= 8 || !resource || !kind || kind != ((remaining >> (4 * slot)) & 15))
            return INVALID_ARGUMENT;
        remaining &= ~(15u << (4 * slot));
        // SPIR-V bindings can have gaps. Descriptors occupy contiguous user
        // SGPRs in increasing binding order. Buffers use four and images eight.
        uint32_t *dst = user + descriptor_words(cs->layout & ((1u << (4 * slot)) - 1));
        if (kind == WIND_GNM_RW_IMAGE)
        {
            WindGnmImage *img = resource;
            if (img->owner != g || img->data_format != FORMAT_RGBA8 || img->last_level || img->multisample.base)
                return INVALID_ARGUMENT;
            dst[0] = (uintptr_t)img->memory.base >> 8;
            dst[1] = (FORMAT_RGBA8 << 20) | (1u << 30);
            dst[2] = (img->width - 1u) | ((img->height - 1u) << 14) | (7u << 28);
            dst[3] = XYZW | (LINEAR_ALIGNED << 20) | (1u << 26) | (9u << 28);
            dst[4] = (img->pitch - 1u) << 13;
        }
        else
        {
            WindGnmBuffer *buffer = resource;
            if (buffer->owner != g || buffer->layout)
                return INVALID_ARGUMENT;
            uintptr_t address = (uintptr_t)buffer->memory.base;
            dst[0] = (uint32_t)address;
            dst[1] = address >> 32;
            dst[2] = buffer->bytes;
            dst[3] = XYZW | (4u << 12) | (4u << 15) | (4u << 27); // raw, byte-addressed uint32
        }
    }
    if (remaining)
        return INVALID_ARGUMENT;
    int status = wind_gnm_finish(g);
    if (status)
        return status;

    const uint32_t words = descriptor_words(cs->layout);
    // The public headers do not declare usable CS function signatures. Emit
    // validated compute PM4 through the same GNM command buffer submission.
    const uint32_t compute = 2;
    WORDS(pm4(PKT_ACQUIRE_MEM, 6), (1u << 18) | (3u << 22) | (1u << 27), ~0u, 0xffu, 0, 0, 10);
    WORDS(pm4(PKT_SET_SH_REG, 7) | compute, 0x204, 0, 0, 0, cs->x, cs->y, cs->z);
    WORDS(pm4(PKT_SET_SH_REG, 3) | compute, 0x20c, (uintptr_t)cs->memory.base >> 8, 0);
    // GID xyz follow the descriptors in SGPRs. Local IDs are v0, v1 and v2.
    WORDS(pm4(PKT_SET_SH_REG, 3) | compute, 0x212, 0x000c0000u | cs->resources,
          (words << 1) | (7u << 7) | (2u << 11));
    WORDS(pm4(PKT_SET_SH_REG, words + 1) | compute, 0x240);
    emit(g, user, words);
    WORDS(pm4(0x15, 4) | compute, x, y, z, 1); // DISPATCH_DIRECT
    WORDS(pm4(0x46, 1) | compute, 7u | (4u << 8)); // CS_PARTIAL_FLUSH
    return submit(g, 0x14); // CACHE_FLUSH_AND_INV_TS_EVENT
}
