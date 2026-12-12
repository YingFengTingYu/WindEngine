namespace WindEngine.Text.Shaping.Scripts;

internal enum KannadaPosition : byte { Start, Reph, BeforeBase, Base, BeforeSubjoined, BelowBase, AfterSubjoined, PostBase, Sign, End }

[Flags]
internal enum KannadaForm : byte { None = 0, Reph = 1, Half = 2, PostBase = 4, PreBase = 8 }
