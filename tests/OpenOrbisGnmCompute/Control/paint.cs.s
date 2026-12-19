; s[0:3] input values, s[4:11] RGBA8 storage image
; Write red for values[0] == 2, green otherwise.
.text
buffer_load_dword v2, off, s[0:3], 0
s_waitcnt vmcnt(0)
v_cmp_eq_u32 vcc, 2, v2
v_mov_b32 v4, 0
v_mov_b32 v5, 1.0
v_cndmask_b32 v2, 0, v5, vcc
v_cndmask_b32 v3, 1.0, v4, vcc
image_store v[2:5], v[0:1], s[4:11] dmask:0xf unorm
s_endpgm
