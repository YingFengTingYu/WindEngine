; GPU reference independent of the WindFX converter. s[12:13] points to
; the per-draw secondary T#/S# table. Export one sample per color buffer.
.text
s_mov_b32 m0, s16
s_load_dwordx8 s[24:31], s[12:13], 0
s_load_dwordx4 s[20:23], s[12:13], 8
v_interp_p1_f32 v2, v0, attr0.x
v_interp_p1_f32 v3, v0, attr0.y
v_interp_p2_f32 v2, v1, attr0.x
v_interp_p2_f32 v3, v1, attr0.y
image_sample_lz v[4:7], v[2:3], s[0:7], s[8:11] dmask:0xf
s_waitcnt lgkmcnt(0)
image_sample_lz v[8:11], v[2:3], s[24:31], s[20:23] dmask:0xf
s_waitcnt vmcnt(0)
v_cvt_pkrtz_f16_f32 v0, v4, v5
v_cvt_pkrtz_f16_f32 v1, v6, v7
v_cvt_pkrtz_f16_f32 v2, v8, v9
v_cvt_pkrtz_f16_f32 v3, v10, v11
exp mrt0 v0, v0, v1, v1 compr vm
exp mrt1 v2, v2, v3, v3 done compr vm
s_endpgm
