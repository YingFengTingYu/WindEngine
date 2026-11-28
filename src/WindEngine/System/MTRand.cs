using System;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    public struct MTRand
    {
        [System.Runtime.CompilerServices.InlineArray(MtrandN)]
        private struct MTRandBuffer<T>
        {
            private T t;
        }

        private const int MtrandM = 397;
        private const int MtrandN = 624;
        private const uint MatrixA = 0x9908b0dfU;
        private const uint UpperMask = 0x80000000U;
        private const uint LowerMask = 0x7fffffffU;
        private const uint TemperingMaskB = 0x9d2c5680U;
        private const uint TemperingMaskC = 0xefc60000U;
        public const int DataLength = MtrandN * sizeof(uint);
        public const int StateLength = MtrandN;
        private static uint TEMPERING_SHIFT_U(uint y) => y >> 11;
        private static uint TEMPERING_SHIFT_S(uint y) => y << 7;
        private static uint TEMPERING_SHIFT_T(uint y) => y << 15;
        private static uint TEMPERING_SHIFT_L(uint y) => y >> 18;
        private static readonly uint[] mag01 = [0, MatrixA];
        private MTRandBuffer<uint> mt;
        private uint mti;
        public MTRand(uint seed)
        {
            SRand(seed);
        }

        public MTRand()
        {
            SRand(4357U);
        }

        public void SRand(uint seed)
        {
            if (seed == 0)
            {
                seed = 4357U;
            }

            /* setting initial seeds to mt[MTRAND_N] using         */
            /* the generator Line 25 of Table 1 in          */
            /* [KNUTH 1981, The Art of Computer Programming */
            /*    Vol. 2 (2nd Ed.), pp102]                  */
            this.mt[0] = seed & 0xffffffffU;
            for (this.mti = 1; this.mti < MtrandN; this.mti++)
            {
                this.mt[(int)this.mti] = 1812433253U * (this.mt[(int)this.mti - 1] ^ (this.mt[(int)this.mti - 1] >> 30)) + this.mti;
                /* See Knuth TAOCP Vol2. 3rd Ed. P.106 for multiplier. */
                /* In the previous versions, MSBs of the seed affect   */
                /* only MSBs of the array mt[].                        */
                /* 2002/01/09 modified by Makoto Matsumoto             */
                this.mt[(int)this.mti] &= 0xffffffffU;
                /* for >32 bit machines */
            }
        }

        public uint Next()
        {
            uint y;
            /* mag01[x] = x * MATRIX_A  for x=0,1 */
            if (this.mti >= MtrandN)
            { /* generate MTRAND_N words at one time */
                int kk;
                for (kk = 0; kk < MtrandN - MtrandM; kk++)
                {
                    y = (this.mt[kk] & UpperMask) | (this.mt[kk + 1] & LowerMask);
                    this.mt[kk] = this.mt[kk + MtrandM] ^ (y >> 1) ^ mag01[y & 0x1UL];
                }

                for (; kk < MtrandN - 1; kk++)
                {
                    y = (this.mt[kk] & UpperMask) | (this.mt[kk + 1] & LowerMask);
                    this.mt[kk] = this.mt[kk + (MtrandM - MtrandN)] ^ (y >> 1) ^ mag01[y & 0x1UL];
                }

                y = (this.mt[MtrandN - 1] & UpperMask) | (this.mt[0] & LowerMask);
                this.mt[MtrandN - 1] = this.mt[MtrandM - 1] ^ (y >> 1) ^ mag01[y & 0x1UL];
                this.mti = 0;
            }

            y = this.mt[(int)this.mti++];
            y ^= TEMPERING_SHIFT_U(y);
            y ^= TEMPERING_SHIFT_S(y) & TemperingMaskB;
            y ^= TEMPERING_SHIFT_T(y) & TemperingMaskC;
            y ^= TEMPERING_SHIFT_L(y);
            y &= 0x7FFFFFFF;
            return y;
        }

        public uint Next(uint range)
        {
            return Next() % range;
        }

        public float Next(float range)
        {
            // must be double
            return (float)(Next() * range / (double)0x7FFFFFFF);
        }

        public uint[] CaptureState(out int index)
        {
            uint[] state = new uint[StateLength];
            for (int i = 0; i < StateLength; i++)
            {
                state[i] = this.mt[i];
            }

            index = checked((int)this.mti);
            return state;
        }

        public void RestoreState(ReadOnlySpan<uint> state, int index)
        {
            if (state.Length != StateLength)
            {
                throw new ArgumentException($"The Mersenne Twister state must contain {StateLength} values.", nameof(state));
            }

            if ((uint)index > StateLength)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            for (int i = 0; i < StateLength; i++)
            {
                this.mt[i] = state[i];
            }

            this.mti = (uint)index;
        }
    }
}
