using System;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    public struct MTRand
    {
#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MTRandBuffer<T>
        {
            private uint element0, element1, element2, element3, element4, element5, element6, element7;
            private uint element8, element9, element10, element11, element12, element13, element14, element15;
            private uint element16, element17, element18, element19, element20, element21, element22, element23;
            private uint element24, element25, element26, element27, element28, element29, element30, element31;
            private uint element32, element33, element34, element35, element36, element37, element38, element39;
            private uint element40, element41, element42, element43, element44, element45, element46, element47;
            private uint element48, element49, element50, element51, element52, element53, element54, element55;
            private uint element56, element57, element58, element59, element60, element61, element62, element63;
            private uint element64, element65, element66, element67, element68, element69, element70, element71;
            private uint element72, element73, element74, element75, element76, element77, element78, element79;
            private uint element80, element81, element82, element83, element84, element85, element86, element87;
            private uint element88, element89, element90, element91, element92, element93, element94, element95;
            private uint element96, element97, element98, element99, element100, element101, element102, element103;
            private uint element104, element105, element106, element107, element108, element109, element110, element111;
            private uint element112, element113, element114, element115, element116, element117, element118, element119;
            private uint element120, element121, element122, element123, element124, element125, element126, element127;
            private uint element128, element129, element130, element131, element132, element133, element134, element135;
            private uint element136, element137, element138, element139, element140, element141, element142, element143;
            private uint element144, element145, element146, element147, element148, element149, element150, element151;
            private uint element152, element153, element154, element155, element156, element157, element158, element159;
            private uint element160, element161, element162, element163, element164, element165, element166, element167;
            private uint element168, element169, element170, element171, element172, element173, element174, element175;
            private uint element176, element177, element178, element179, element180, element181, element182, element183;
            private uint element184, element185, element186, element187, element188, element189, element190, element191;
            private uint element192, element193, element194, element195, element196, element197, element198, element199;
            private uint element200, element201, element202, element203, element204, element205, element206, element207;
            private uint element208, element209, element210, element211, element212, element213, element214, element215;
            private uint element216, element217, element218, element219, element220, element221, element222, element223;
            private uint element224, element225, element226, element227, element228, element229, element230, element231;
            private uint element232, element233, element234, element235, element236, element237, element238, element239;
            private uint element240, element241, element242, element243, element244, element245, element246, element247;
            private uint element248, element249, element250, element251, element252, element253, element254, element255;
            private uint element256, element257, element258, element259, element260, element261, element262, element263;
            private uint element264, element265, element266, element267, element268, element269, element270, element271;
            private uint element272, element273, element274, element275, element276, element277, element278, element279;
            private uint element280, element281, element282, element283, element284, element285, element286, element287;
            private uint element288, element289, element290, element291, element292, element293, element294, element295;
            private uint element296, element297, element298, element299, element300, element301, element302, element303;
            private uint element304, element305, element306, element307, element308, element309, element310, element311;
            private uint element312, element313, element314, element315, element316, element317, element318, element319;
            private uint element320, element321, element322, element323, element324, element325, element326, element327;
            private uint element328, element329, element330, element331, element332, element333, element334, element335;
            private uint element336, element337, element338, element339, element340, element341, element342, element343;
            private uint element344, element345, element346, element347, element348, element349, element350, element351;
            private uint element352, element353, element354, element355, element356, element357, element358, element359;
            private uint element360, element361, element362, element363, element364, element365, element366, element367;
            private uint element368, element369, element370, element371, element372, element373, element374, element375;
            private uint element376, element377, element378, element379, element380, element381, element382, element383;
            private uint element384, element385, element386, element387, element388, element389, element390, element391;
            private uint element392, element393, element394, element395, element396, element397, element398, element399;
            private uint element400, element401, element402, element403, element404, element405, element406, element407;
            private uint element408, element409, element410, element411, element412, element413, element414, element415;
            private uint element416, element417, element418, element419, element420, element421, element422, element423;
            private uint element424, element425, element426, element427, element428, element429, element430, element431;
            private uint element432, element433, element434, element435, element436, element437, element438, element439;
            private uint element440, element441, element442, element443, element444, element445, element446, element447;
            private uint element448, element449, element450, element451, element452, element453, element454, element455;
            private uint element456, element457, element458, element459, element460, element461, element462, element463;
            private uint element464, element465, element466, element467, element468, element469, element470, element471;
            private uint element472, element473, element474, element475, element476, element477, element478, element479;
            private uint element480, element481, element482, element483, element484, element485, element486, element487;
            private uint element488, element489, element490, element491, element492, element493, element494, element495;
            private uint element496, element497, element498, element499, element500, element501, element502, element503;
            private uint element504, element505, element506, element507, element508, element509, element510, element511;
            private uint element512, element513, element514, element515, element516, element517, element518, element519;
            private uint element520, element521, element522, element523, element524, element525, element526, element527;
            private uint element528, element529, element530, element531, element532, element533, element534, element535;
            private uint element536, element537, element538, element539, element540, element541, element542, element543;
            private uint element544, element545, element546, element547, element548, element549, element550, element551;
            private uint element552, element553, element554, element555, element556, element557, element558, element559;
            private uint element560, element561, element562, element563, element564, element565, element566, element567;
            private uint element568, element569, element570, element571, element572, element573, element574, element575;
            private uint element576, element577, element578, element579, element580, element581, element582, element583;
            private uint element584, element585, element586, element587, element588, element589, element590, element591;
            private uint element592, element593, element594, element595, element596, element597, element598, element599;
            private uint element600, element601, element602, element603, element604, element605, element606, element607;
            private uint element608, element609, element610, element611, element612, element613, element614, element615;
            private uint element616, element617, element618, element619, element620, element621, element622, element623;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<uint> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, MtrandN);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<uint> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), MtrandN);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref uint this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<uint> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [System.Runtime.CompilerServices.InlineArray(MtrandN)]
        private struct MTRandBuffer<T>
        {
            private T t;
        }
#endif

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
                this.mt[i] = BclCompat.ReadAt(state,i);
            }

            this.mti = (uint)index;
        }
    }
}
