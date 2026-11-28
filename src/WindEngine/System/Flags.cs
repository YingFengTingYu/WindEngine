namespace WindEngine
{
    internal static class GlobalMembersFlags
    {
        public static void ModFlags(ref int flags, FlagsMod flagMod)
        {
            flags = (flags | flagMod.AddFlags) & ~flagMod.RemoveFlags;
        }

        public static int GetModFlags(int flags, FlagsMod flagMod)
        {
            return (flags | flagMod.AddFlags) & ~flagMod.RemoveFlags;
        }
    }

    public struct FlagsMod
    {
        public void CopyFrom(FlagsMod source)
        {
            this.AddFlags = source.AddFlags;
            this.RemoveFlags = source.RemoveFlags;
        }

        public int AddFlags;
        public int RemoveFlags;
    }

    public struct ModalFlags
    {
        public void ModFlags(ref FlagsMod flagsMod)
        {
            GlobalMembersFlags.ModFlags(ref this.OverFlags, flagsMod);
            GlobalMembersFlags.ModFlags(ref this.UnderFlags, flagsMod);
        }

        public int GetFlags()
        {
            if (!this.IsOver)
            {
                return this.UnderFlags;
            }

            return this.OverFlags;
        }

        public int OverFlags;
        public int UnderFlags;
        public bool IsOver;
    }

    public struct AutoModalFlags
    {
        public AutoModalFlags(ModalFlags modalFlags, FlagsMod flagMod)
        {
            this.ModalFlags = modalFlags;
            this.OldOverFlags = modalFlags.OverFlags;
            this.OldUnderFlags = modalFlags.UnderFlags;
            modalFlags.ModFlags(ref flagMod);
        }

        public void Dispose()
        {
            this.ModalFlags.OverFlags = this.OldOverFlags;
            this.ModalFlags.UnderFlags = this.OldUnderFlags;
        }

        public ModalFlags ModalFlags;
        public int OldOverFlags;
        public int OldUnderFlags;
    }
}
