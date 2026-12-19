; Sample a whole texture or repeat inside an atlas view. s16 is the
; primitive mask after the image, sampler and material buffer descriptors.
.text
s_mov_b32 m0, s16
s_buffer_load_dwordx8 s[24:31], s[12:15], 0x14
s_mov_b64 s[18:19], exec
s_wqm_b64 exec, exec
v_interp_p1_f32 v2, v0, attr0.x
v_interp_p1_f32 v3, v0, attr0.y
v_interp_p2_f32 v2, v1, attr0.x
v_interp_p2_f32 v3, v1, attr0.y
s_waitcnt lgkmcnt(0)
s_cmp_eq_u32 s30, 0
s_cbranch_scc1 .sample
; Clamp repeated coordinates to the interior half-texel to exclude neighbors.
v_fract_f32 v2, v2
v_fract_f32 v3, v3
v_mul_f32 v2, s26, v2
v_mul_f32 v3, s27, v3
v_max_f32 v2, s30, v2
v_max_f32 v3, s31, v3
v_mov_b32 v4, s26
v_mov_b32 v5, s27
v_subrev_f32 v4, s30, v4
v_subrev_f32 v5, s31, v5
v_min_f32 v2, v4, v2
v_min_f32 v3, v5, v3
v_add_f32 v2, s24, v2
v_add_f32 v3, s25, v3
.sample:
image_sample v[4:7], v[2:3], s[0:7], s[8:11] dmask:0xf
s_mov_b64 exec, s[18:19]
v_interp_p1_f32 v8, v0, attr1.x
v_interp_p1_f32 v9, v0, attr1.y
v_interp_p1_f32 v10, v0, attr1.z
v_interp_p1_f32 v11, v0, attr1.w
v_interp_p1_f32 v12, v0, attr2.x
v_interp_p1_f32 v13, v0, attr2.y
v_interp_p1_f32 v14, v0, attr2.z
v_interp_p2_f32 v8, v1, attr1.x
v_interp_p2_f32 v9, v1, attr1.y
v_interp_p2_f32 v10, v1, attr1.z
v_interp_p2_f32 v11, v1, attr1.w
v_interp_p2_f32 v12, v1, attr2.x
v_interp_p2_f32 v13, v1, attr2.y
v_interp_p2_f32 v14, v1, attr2.z
s_waitcnt vmcnt(0)
v_mul_f32 v4, v4, v8
v_mul_f32 v5, v5, v9
v_mul_f32 v6, v6, v10
v_mul_f32 v7, v7, v11
v_cmpx_le_f32 vcc, s28, v7
s_cmp_eq_u32 s28, 0xbf800000
s_cbranch_scc1 .blend
v_add_f32 v4, v4, v12
v_add_f32 v5, v5, v13
v_add_f32 v6, v6, v14
v_mov_b32 v7, 1.0
s_branch .export
.blend:
v_mul_f32 v4, v4, v11
v_mul_f32 v5, v5, v11
v_mul_f32 v6, v6, v11
v_mac_f32 v4, v12, v7
v_mac_f32 v5, v13, v7
v_mac_f32 v6, v14, v7
.export:
v_cvt_pkrtz_f16_f32 v0, v4, v5
v_cvt_pkrtz_f16_f32 v1, v6, v7
exp mrt0 v0, v0, v1, v1 done compr vm
s_endpgm
