; GFX7 vertex program. v0 = automatic vertex index, s[0:3] = 32-byte V#.
; Positions arrive in clip space, colors are premultiplied RGBA.
.text
buffer_load_dwordx4 v[2:5], v0, s[0:3], 0 idxen
buffer_load_dwordx4 v[6:9], v0, s[0:3], 0 idxen offset:16
v_mov_b32 v10, 0
v_mov_b32 v11, 1.0
s_waitcnt vmcnt(0)
exp pos0 v2, v3, v10, v11 done
exp param0 v4, v5, off, off
exp param1 v6, v7, v8, v9
s_endpgm
