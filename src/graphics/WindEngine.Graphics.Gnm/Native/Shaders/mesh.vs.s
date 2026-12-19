; MeshVertex3D: position.xyz, normal.xyz, uv.xy, color.rgba. s[4:7]
; describes the row-major world-view-projection matrix and material.
.text
.ifdef INSTANCED
; VGPR_COMP_CNT=3 supplies the plain instance ID in v3 before the vertex fetch.
v_mov_b32 v1, v3
.endif
buffer_load_dwordx4 v[2:5], v0, s[0:3], 0 idxen
buffer_load_dwordx4 v[6:9], v0, s[0:3], 0 idxen offset:16
buffer_load_dwordx4 v[10:13], v0, s[0:3], 0 idxen offset:32

; s[8:11] is a table of matrices with 64-byte stride. Transform the
; bind-space position (v2..v4, 1) using the selected row-vector matrix.
.macro transform id
buffer_load_dwordx4 v[28:31], \id, s[8:11], 0 idxen
buffer_load_dwordx4 v[32:35], \id, s[8:11], 0 idxen offset:16
buffer_load_dwordx4 v[36:39], \id, s[8:11], 0 idxen offset:32
buffer_load_dwordx4 v[40:43], \id, s[8:11], 0 idxen offset:48
s_waitcnt vmcnt(0)
v_mul_f32 v28, v2, v28
v_mul_f32 v29, v2, v29
v_mul_f32 v30, v2, v30
v_mul_f32 v31, v2, v31
v_mac_f32 v28, v3, v32
v_mac_f32 v29, v3, v33
v_mac_f32 v30, v3, v34
v_mac_f32 v31, v3, v35
v_mac_f32 v28, v4, v36
v_mac_f32 v29, v4, v37
v_mac_f32 v30, v4, v38
v_mac_f32 v31, v4, v39
v_add_f32 v28, v28, v40
v_add_f32 v29, v29, v41
v_add_f32 v30, v30, v42
v_add_f32 v31, v31, v43
.endm

.ifdef SKINNED
; MeshSkinWeights: four packed unsigned shorts, then four floats.
buffer_load_dwordx2 v[18:19], v0, s[12:15], 0 idxen
buffer_load_dwordx4 v[20:23], v0, s[12:15], 0 idxen offset:8
s_waitcnt vmcnt(0)
v_and_b32 v24, 0xffff, v18
v_lshrrev_b32 v25, 16, v18
v_and_b32 v26, 0xffff, v19
v_lshrrev_b32 v27, 16, v19
.macro accumulate id, weight
transform \id
v_mac_f32 v14, v28, \weight
v_mac_f32 v15, v29, \weight
v_mac_f32 v16, v30, \weight
v_mac_f32 v17, v31, \weight
.endm
transform v24
v_mul_f32 v14, v28, v20
v_mul_f32 v15, v29, v20
v_mul_f32 v16, v30, v20
v_mul_f32 v17, v31, v20
accumulate v25, v21
accumulate v26, v22
accumulate v27, v23
v_mov_b32 v2, v14
v_mov_b32 v3, v15
v_mov_b32 v4, v16
v_mov_b32 v1, v17
.else
.ifdef INSTANCED
transform v1
v_mov_b32 v2, v28
v_mov_b32 v3, v29
v_mov_b32 v4, v30
v_mov_b32 v1, v31
.else
v_mov_b32 v1, 1.0
.endif
.endif

; Matrix and skin descriptors are no longer in use. Reuse their SGPRs.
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
v_mac_f32 v14, s20, v1
v_mac_f32 v15, s21, v1
v_mac_f32 v16, s22, v1
v_mac_f32 v17, s23, v1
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
