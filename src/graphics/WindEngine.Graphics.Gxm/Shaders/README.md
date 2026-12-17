# GXM sprite programs

These two GXP programs and the accompanying Cg sources come from [SDL's Vita renderer](https://github.com/libsdl-org/SDL/tree/5f0346cbbcd6d7cc9a244713938b3131c0e99d99/src/render/vitagxm) under the [zlib license](LICENSE.txt). The GXP files are the unmodified byte arrays gxm_shader_texture_v and gxm_shader_texture_f from SDL_render_vita_gxm_shaders.h. No SDL runtime is linked. The vertex stream carries xy, uv, and premultiplied RGBA as 8 floats.
