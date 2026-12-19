; s[0:3] parameters, s[4:7] input, s[8:11] output
; Double 32-bit entries below parameters.count, with 64 threads per group.
.text
s_buffer_load_dword s15, s[0:3], 0
s_lshl_b32 s16, s12, 6
v_add_i32 v0, vcc, s16, v0
s_waitcnt lgkmcnt(0)
v_cmpx_gt_u32 vcc, s15, v0
s_cbranch_execz .end
v_lshlrev_b32 v0, 2, v0
buffer_load_dword v1, v0, s[4:7], 0 offen
s_waitcnt vmcnt(0)
v_lshlrev_b32 v1, 1, v1
buffer_store_dword v1, v0, s[8:11], 0 offen
.end:
s_endpgm
