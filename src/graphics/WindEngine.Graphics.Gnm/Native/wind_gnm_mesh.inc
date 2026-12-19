// Included by wind_gnm.c. Indexed meshes own a persistent GPU allocation.
int wind_gnm_create_mesh(WindGnm *g, const WindGnmMeshVertex *vertices, int vertex_count,
                         const uint32_t *indices, int index_count, WindGnmMesh **result)
{
    if (!g || !vertices || !indices || !result || vertex_count <= 0 || index_count <= 0 || index_count % 3)
        return INVALID_ARGUMENT;
    *result = NULL;
    if (g->error)
        return g->error;
    for (int i = 0; i < index_count; ++i)
        if (indices[i] >= (uint32_t)vertex_count)
            return INVALID_ARGUMENT;
    WindGnmMesh *mesh = calloc(1, sizeof(*mesh));
    if (!mesh)
        return OUT_OF_MEMORY;
    size_t vertex_bytes = vertex_count * sizeof(*vertices), index_bytes = index_count * sizeof(*indices);
    int status = allocate(&mesh->memory, vertex_bytes + index_bytes);
    if (status)
    {
        free(mesh);
        return status;
    }
    memcpy(mesh->memory.base, vertices, vertex_bytes);
    memcpy((uint8_t *)mesh->memory.base + vertex_bytes, indices, index_bytes);
    mesh->vertex_count = vertex_count;
    mesh->index_count = index_count;
    mesh->owner = g;
    mesh->next = g->meshes;
    g->meshes = mesh;
    *result = mesh;
    return 0;
}

int wind_gnm_update_mesh(WindGnm *g, WindGnmMesh *mesh, const WindGnmMeshVertex *vertices, int vertex_count)
{
    if (!g || !vertices || !mesh || mesh->owner != g || vertex_count != mesh->vertex_count)
        return INVALID_ARGUMENT;
    if (mesh->used > g->submitted || g->error)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    memcpy(mesh->memory.base, vertices, vertex_count * sizeof(*vertices));
    return 0;
}

int wind_gnm_free_mesh(WindGnm *g, WindGnmMesh *mesh)
{
    if (!g || !mesh)
        return INVALID_ARGUMENT;
    WindGnmMesh **slot = &g->meshes;
    while (*slot && *slot != mesh)
        slot = &(*slot)->next;
    if (!*slot)
        return INVALID_ARGUMENT;
    if (mesh->used > g->submitted || g->error)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    int status = release(&mesh->memory);
    *slot = mesh->next;
    free(mesh);
    return status;
}

static int begin_mesh(WindGnm *g, WindGnmImage *dst)
{
    int status = create_depth(dst);
    if (status)
        return status;
    status = begin(g, dst, NULL);
    if (status)
        return status;
    status = bind_vertex(g, 1);
    if (status)
        return status;
    uintptr_t address = (uintptr_t)g->work.base + 1536;
    // Three center-interpolated parameters. KILL_ENABLE with late Z keeps
    // alpha-tested holes from modifying depth.
    uint32_t ps[] = {address >> 8, 0, 0x000c0103u, 16 << 1, 0, 4, 2, 2, 3, 1 << 24, 0x40, 15};
    status = sceGnmSetPsShader350(g->cursor, 40, ps);
    if (status)
        return g->error = status;
    g->cursor += 40;
    CTX(0x28644, 0, 1, 2);
    CTX(0x28810, 1u << 19); // DX_CLIP_SPACE_DEF: clip depth 0..w
    CTX(0x2844c, bits(1.0f), 0); // Z scale and offset
    WORDS(pm4(0x2a, 1), 1); // INDEX_TYPE: 32-bit
    g->mesh_mode = 1;
    return 0;
}

static int draw_mesh(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, WindGnmMesh *mesh, const float *constants)
{
    if (!g || !src || src->owner != g || dst == src || !constants || (mesh && mesh->owner != g) ||
        (dst && (dst->owner != g || dst->data_format != FORMAT_RGBA8 || dst->last_level)))
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!dst)
        dst = &g->display[g->current];
    if ((g->target && (!g->mesh_mode || dst != g->target)) || g->cursor - g->commands + 384 > COMMAND_BYTES / 4 ||
        g->constant_count == CONSTANT_CAPACITY)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    if (!g->target)
    {
        int status = begin_mesh(g, dst);
        if (status)
            return status;
    }
    uintptr_t v = mesh ? (uintptr_t)mesh->memory.base : (uintptr_t)g->work.base + 2048;
    uint8_t *data = g->constants + CONSTANT_BYTES * g->constant_count++;
    const uint32_t bytes = 28 * sizeof(float);
    memcpy(data, constants, bytes);
    uintptr_t c = (uintptr_t)data;
    const uint32_t vsharp = XYZW | (7u << 12) | (14u << 15) | (4u << 27);
    WORDS(pm4(PKT_SET_SH_REG, 9), (0xb130 - 0xb000) / 4, v, (v >> 32) | (48u << 16), mesh ? mesh->vertex_count : 3,
          vsharp, c, c >> 32, bytes, vsharp);
    bind_texture(g, src, 1, constants[26] == 0);
    WORDS(pm4(PKT_SET_SH_REG, 5), (0xb060 - 0xb000) / 4, c, c >> 32, bytes, vsharp);
    int blend = constants[24] < 0;
    CTX(0x28238, mesh ? 15u : 0u);
    CTX(0x28780, blend ? blending(WIND_GNM_NORMAL) : 0);
    // LESS_EQUAL for geometry. The clear triangle passes ALWAYS. Translucent
    // geometry tests depth but never writes it.
    CTX(0x28800, 2u | (blend ? 0 : 4u) | ((mesh ? 3u : 7u) << 4));
    int status;
    if (mesh)
    {
        const void *indices = (const void *)(v + mesh->vertex_count * sizeof(WindGnmMeshVertex));
        status = sceGnmDrawIndex(g->cursor, 10, mesh->index_count, indices, (OrbisGnmDrawFlags){0});
        g->cursor += 10;
        mesh->used = g->submitted + 1;
    }
    else
    {
        status = sceGnmDrawIndexAuto(g->cursor, 7, 3, (OrbisGnmDrawFlags){0});
        g->cursor += 7;
    }
    if (status)
        return g->error = status;
    dst->used = src->used = g->submitted + 1;
    return 0;
}

int wind_gnm_draw_mesh(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, WindGnmMesh *mesh, const float *constants)
{
    if (!mesh)
        return INVALID_ARGUMENT;
    return draw_mesh(g, dst, src, mesh, constants);
}

int wind_gnm_clear_depth(WindGnm *g, WindGnmImage *dst, WindGnmImage *white, float depth)
{
    if (!(depth >= 0 && depth <= 1))
        return INVALID_ARGUMENT;
    float constants[28] = {[0] = 1, [5] = 1, [14] = depth, [15] = 1, [22] = 1, [23] = 1};
    return draw_mesh(g, dst, white, NULL, constants);
}
