.assembly extern mscorlib {}
.assembly LinkedExportsManifest {}
.module LinkedExportsManifest.dll

.file LinkedExports.netmodule

.class extern public LinkedExports.Listed
{
    .file LinkedExports.netmodule
}

.class extern nested public ListedNested
{
    .class extern LinkedExports.Listed
}

.class public auto ansi LinkedExports.MainType extends [mscorlib]System.Object {}
