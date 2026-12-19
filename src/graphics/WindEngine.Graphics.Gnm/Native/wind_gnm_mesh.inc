// Included by wind_gnm.c. Indexed meshes own a persistent GPU allocation.
static int upload_mesh(WindGnm *g, const WindGnmMeshVertex *vertices, int vertex_count,
                       const uint32_t *indices, int index_count, const WindGnmSkinWeights *weights,
                       int joint_count, WindGnmMesh **result)
{
    if (!g || !vertices || !indices || !result || vertex_count <= 0 || index_count <= 0 || index_count % 3)
        return INVALID_ARGUMENT;
    *result = NULL;
    if (g->error)
        return g->error;
    for (int i = 0; i < index_count; ++i)
        if (indices[i] >= (uint32_t)vertex_count)
            return INVALID_ARGUMENT;
    if (weights)
    {
        for (int i = 0; i < vertex_count; ++i)
        {
            float sum = 0;
            for (int lane = 0; lane < 4; ++lane)
            {
                if (weights[i].joints[lane] >= joint_count || !(weights[i].weights[lane] >= 0))
                    return INVALID_ARGUMENT;
                sum += weights[i].weights[lane];
            }
            float delta = sum - 1;
            if (!(delta >= -0.0001f && delta <= 0.0001f))
                return INVALID_ARGUMENT;
        }
    }
    WindGnmMesh *mesh = calloc(1, sizeof(*mesh));
    if (!mesh)
        return OUT_OF_MEMORY;
    size_t vertex_bytes = vertex_count * sizeof(*vertices), index_bytes = index_count * sizeof(*indices);
    size_t weight_bytes = weights ? vertex_count * sizeof(*weights) : 0;
    int status = allocate(&mesh->memory, vertex_bytes + weight_bytes + index_bytes);
    if (status)
    {
        free(mesh);
        return status;
    }
    memcpy(mesh->memory.base, vertices, vertex_bytes);
    uint8_t *skin = (uint8_t *)mesh->memory.base + vertex_bytes;
    if (weights)
        memcpy(skin, weights, weight_bytes);
    memcpy(skin + weight_bytes, indices, index_bytes);
    mesh->vertex_count = vertex_count;
    mesh->index_count = index_count;
    mesh->joint_count = joint_count;
    mesh->owner = g;
    mesh->next = g->meshes;
    g->meshes = mesh;
    *result = mesh;
    return 0;
}

int wind_gnm_create_mesh(WindGnm *g, const WindGnmMeshVertex *vertices, int vertex_count,
                         const uint32_t *indices, int index_count, WindGnmMesh **result)
{
    return upload_mesh(g, vertices, vertex_count, indices, index_count, NULL, 0, result);
}

int wind_gnm_create_skinned_mesh(WindGnm *g, const WindGnmMeshVertex *vertices, int vertex_count,
                                 const uint32_t *indices, int index_count, const WindGnmSkinWeights *weights,
                                 int joint_count, WindGnmMesh **result)
{
    if (!weights || joint_count < 1 || joint_count > WIND_GNM_MAX_JOINTS)
        return INVALID_ARGUMENT;
    return upload_mesh(g, vertices, vertex_count, indices, index_count, weights, joint_count, result);
}

int wind_gnm_update_mesh(WindGnm *g, WindGnmMesh *mesh, const WindGnmMeshVertex *vertices, int vertex_count)
{
    if (!g || !vertices || !mesh || mesh->owner != g || mesh->joint_count || vertex_count != mesh->vertex_count)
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

static int begin_mesh(WindGnm *g, WindGnmImage *dst, int mode)
{
    int status = create_depth(dst);
    if (status)
        return status;
    status = begin(g, dst, NULL);
    if (status)
        return status;
    status = bind_vertex(g, mode);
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
    g->mesh_mode = mode;
    return 0;
}

static int draw_mesh(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, WindGnmMesh *mesh, const float *constants,
                     int mode, const float *matrices, int matrix_count)
{
    if (!g || !src || src->owner != g || dst == src || !constants || (mesh && mesh->owner != g) ||
        (dst && (dst->owner != g || dst->data_format != FORMAT_RGBA8 || dst->last_level)))
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!dst)
        dst = &g->display[g->current];
    // Keep the 28-float material and the following matrix table immutable
    // until this submission retires. A table can span many constant slots.
    const uint32_t matrix_offset = 128, matrix_bytes = matrix_count * 64u;
    uint32_t slots = (matrix_offset + matrix_bytes + CONSTANT_BYTES - 1) / CONSTANT_BYTES;
    if ((g->target && (!g->mesh_mode || dst != g->target)) || g->cursor - g->commands + 384 > COMMAND_BYTES / 4 ||
        g->constant_count + slots > CONSTANT_CAPACITY)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    if (!g->target)
    {
        int status = begin_mesh(g, dst, mode);
        if (status)
            return status;
    }
    else if (g->mesh_mode != mode)
    {
        int status = bind_vertex(g, mode);
        if (status)
            return status;
        g->mesh_mode = mode;
    }
    uintptr_t v = mesh ? (uintptr_t)mesh->memory.base : (uintptr_t)g->work.base + 2048;
    uint8_t *data = g->constants + CONSTANT_BYTES * g->constant_count;
    g->constant_count += slots;
    const uint32_t bytes = 28 * sizeof(float);
    memcpy(data, constants, bytes);
    uintptr_t c = (uintptr_t)data;
    const uint32_t vsharp = XYZW | (7u << 12) | (14u << 15) | (4u << 27);
    WORDS(pm4(PKT_SET_SH_REG, 9), (0xb130 - 0xb000) / 4, v, (v >> 32) | (48u << 16), mesh ? mesh->vertex_count : 3,
          vsharp, c, c >> 32, bytes, vsharp);
    if (matrices)
    {
        memcpy(data + matrix_offset, matrices, matrix_bytes);
        uintptr_t table = c + matrix_offset;
        WORDS(pm4(PKT_SET_SH_REG, 5), (0xb150 - 0xb000) / 4, table, (table >> 32) | (64u << 16),
              matrix_count, vsharp);
        if (mode == VS_SKINNED)
        {
            uintptr_t skin = v + mesh->vertex_count * sizeof(WindGnmMeshVertex);
            WORDS(pm4(PKT_SET_SH_REG, 5), (0xb160 - 0xb000) / 4, skin, (skin >> 32) | (24u << 16),
                  mesh->vertex_count, vsharp);
        }
    }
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
        size_t streams = sizeof(WindGnmMeshVertex) + (mesh->joint_count ? sizeof(WindGnmSkinWeights) : 0);
        const void *indices = (const void *)(v + mesh->vertex_count * streams);
        if (mode == VS_INSTANCED)
            WORDS(pm4(PKT_NUM_INSTANCES, 1), matrix_count);
        status = sceGnmDrawIndex(g->cursor, 10, mesh->index_count, indices, (OrbisGnmDrawFlags){0});
        g->cursor += 10;
        if (mode == VS_INSTANCED)
            WORDS(pm4(PKT_NUM_INSTANCES, 1), 1);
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
    if (!mesh || mesh->joint_count)
        return INVALID_ARGUMENT;
    return draw_mesh(g, dst, src, mesh, constants, VS_MESH, NULL, 0);
}

int wind_gnm_draw_skinned_mesh(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, WindGnmMesh *mesh,
                               const float *constants, const float *palette, int joint_count)
{
    if (!mesh || !palette || !joint_count || mesh->joint_count != joint_count)
        return INVALID_ARGUMENT;
    return draw_mesh(g, dst, src, mesh, constants, VS_SKINNED, palette, joint_count);
}

int wind_gnm_draw_instances(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, WindGnmMesh *mesh,
                            const float *constants, const float *worlds, int instance_count)
{
    if (!mesh || mesh->joint_count || !worlds || instance_count < 1 || instance_count > WIND_GNM_MAX_INSTANCES)
        return INVALID_ARGUMENT;
    return draw_mesh(g, dst, src, mesh, constants, VS_INSTANCED, worlds, instance_count);
}

int wind_gnm_clear_depth(WindGnm *g, WindGnmImage *dst, WindGnmImage *white, float depth)
{
    if (!(depth >= 0 && depth <= 1))
        return INVALID_ARGUMENT;
    float constants[28] = {[0] = 1, [5] = 1, [14] = depth, [15] = 1, [22] = 1, [23] = 1};
    return draw_mesh(g, dst, white, NULL, constants, VS_MESH, NULL, 0);
}
