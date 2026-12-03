.assembly extern LinkedEntry {}
.assembly extern mscorlib {}
.assembly InspectEntry {}
.module InspectEntry.exe

.method public static void Main() cil managed
{
    .entrypoint
    call void [LinkedEntry]Inspect::Check()
    ret
}
