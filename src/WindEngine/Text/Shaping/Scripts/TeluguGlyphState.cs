namespace WindEngine.Text.Shaping.Scripts;

internal enum TeluguPosition : byte { None, Reph, BeforeBase, Base, BeforeSubscript, Below, AfterSubscript, Post, Sign, End }

[Flags]
internal enum TeluguForm : byte { None = 0, Half = 1, Post = 2, Reph = 4, Pref = 8 }
