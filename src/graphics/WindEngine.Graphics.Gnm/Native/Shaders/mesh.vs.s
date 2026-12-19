; MeshVertex3D: position.xyz, normal.xyz, uv.xy, color.rgba. s[4:7]
; describes the row-major world-view-projection matrix and material.
.text
buffer_load_dwordx4 v[2:5], v0, s[0:3], 0 idxen
buffer_load_dwordx4 v[6:9], v0, s[0:3], 0 idxen offset:16
buffer_load_dwordx4 v[10:13], v0, s[0:3], 0 idxen offset:32
s_buffer_load_dwordx16 s[8:23], s[4:7], 0
s_buffer_load_dwordx4 s[24:27], s[4:7], 0x10
s_buffer_load_dword s28, s[4:7], 0x19
s_waitcnt vmcnt(0) lgkmcnt(0)
v_mul_f32 v14, s8, v2
v_mul_f32 v15, s9, v2
v_mul_f32 v16, s10, v2
v_mul_f32 v17, s11, v2
v_mac_f32 v14, s12, v3
v_mac_f32 v15, s13, v3
v_mac_f32 v16, s14, v3
v_mac_f32 v17, s15, v3
v_mac_f32 v14, s16, v4
v_mac_f32 v15, s17, v4
v_mac_f32 v16, s18, v4
v_mac_f32 v17, s19, v4
v_add_f32 v14, s20, v14
v_add_f32 v15, s21, v15
v_add_f32 v16, s22, v16
v_add_f32 v17, s23, v17
exp pos0 v14, v15, v16, v17 done
exp param0 v8, v9, off, off
v_mul_f32 v10, s24, v10
v_mul_f32 v11, s25, v11
v_mul_f32 v12, s26, v12
v_mul_f32 v13, s27, v13
exp param1 v10, v11, v12, v13
; LitMesh3D stores its prepared fog RGB in the normal fields.
v_mul_f32 v5, s28, v5
v_mul_f32 v6, s28, v6
v_mul_f32 v7, s28, v7
exp param2 v5, v6, v7, off
s_endpgm
