; GFX7 pixel program. s[0:7] = T#, s[8:11] = S#, s12 = primitive mask.
; v[0:1] carry the perspective-correct center interpolation coordinates.
.text
s_mov_b32 m0, s12
; Derivatives require helpers for the uncovered pixels in each quad.
s_mov_b64 s[14:15], exec
s_wqm_b64 exec, exec
v_interp_p1_f32 v2, v0, attr0.x
v_interp_p1_f32 v3, v0, attr0.y
v_interp_p2_f32 v2, v1, attr0.x
v_interp_p2_f32 v3, v1, attr0.y
image_sample v[4:7], v[2:3], s[0:7], s[8:11] dmask:0xf
s_mov_b64 exec, s[14:15]
v_interp_p1_f32 v8, v0, attr1.x
v_interp_p1_f32 v9, v0, attr1.y
v_interp_p1_f32 v10, v0, attr1.z
v_interp_p1_f32 v11, v0, attr1.w
v_interp_p2_f32 v8, v1, attr1.x
v_interp_p2_f32 v9, v1, attr1.y
v_interp_p2_f32 v10, v1, attr1.z
v_interp_p2_f32 v11, v1, attr1.w
s_waitcnt vmcnt(0)
v_mul_f32 v4, v4, v8
v_mul_f32 v5, v5, v9
v_mul_f32 v6, v6, v10
v_mul_f32 v7, v7, v11
v_cvt_pkrtz_f16_f32 v0, v4, v5
v_cvt_pkrtz_f16_f32 v1, v6, v7
exp mrt0 v0, v0, v1, v1 done compr vm
s_endpgm
