namespace WindEngine
{
    public static class RandomNumbers
    {
        public static MTRand GMTRand = new MTRand();
        public static int Rand()
        {
            return (int)GMTRand.Next();
        }

        public static int Rand(int range)
        {
            return (int)GMTRand.Next((uint)range);
        }

        public static float Rand(float range)
        {
            return GMTRand.Next(range);
        }

        internal static int NextLinearCongruential(int seed)
        {
            long next = unchecked(seed * 0x5DEECE66DL + 0xBL);
            return (int)(next & 0x7FFFFFFFL);
        }

        public static void SRand(uint seed)
        {
            GMTRand.SRand(seed);
        }
    }
}
