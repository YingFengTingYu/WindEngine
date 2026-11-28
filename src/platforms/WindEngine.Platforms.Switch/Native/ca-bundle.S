/* Public Mozilla trust anchors consumed by the independent Mbed TLS verifier. */
.section .rodata
.global wind_nx_ca_bundle
.global wind_nx_ca_bundle_size
.balign 8
wind_nx_ca_bundle:
.incbin "cacert.pem"
.byte 0
.Lca_end:
.balign 8
wind_nx_ca_bundle_size:
.quad .Lca_end - wind_nx_ca_bundle
/* Size excludes alignment padding and includes the PEM parser's terminating NUL. */
