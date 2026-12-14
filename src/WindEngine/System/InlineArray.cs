namespace WindEngine
{
#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray1<T>
    {
        private T element0;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(1)]
    public struct InlineArray1<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray20<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(20)]
    public struct InlineArray20<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray25<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(25)]
    public struct InlineArray25<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray30<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(30)]
    public struct InlineArray30<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray32<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(32)]
    public struct InlineArray32<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray36<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;
        private T element32, element33, element34, element35;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    case 32: return ref element32;
                    case 33: return ref element33;
                    case 34: return ref element34;
                    case 35: return ref element35;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(36)]
    public struct InlineArray36<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray38<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;
        private T element32, element33, element34, element35, element36, element37;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    case 32: return ref element32;
                    case 33: return ref element33;
                    case 34: return ref element34;
                    case 35: return ref element35;
                    case 36: return ref element36;
                    case 37: return ref element37;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(38)]
    public struct InlineArray38<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray40<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;
        private T element32, element33, element34, element35, element36, element37, element38, element39;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    case 32: return ref element32;
                    case 33: return ref element33;
                    case 34: return ref element34;
                    case 35: return ref element35;
                    case 36: return ref element36;
                    case 37: return ref element37;
                    case 38: return ref element38;
                    case 39: return ref element39;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(40)]
    public struct InlineArray40<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray50<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;
        private T element32, element33, element34, element35, element36, element37, element38, element39;
        private T element40, element41, element42, element43, element44, element45, element46, element47;
        private T element48, element49;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    case 32: return ref element32;
                    case 33: return ref element33;
                    case 34: return ref element34;
                    case 35: return ref element35;
                    case 36: return ref element36;
                    case 37: return ref element37;
                    case 38: return ref element38;
                    case 39: return ref element39;
                    case 40: return ref element40;
                    case 41: return ref element41;
                    case 42: return ref element42;
                    case 43: return ref element43;
                    case 44: return ref element44;
                    case 45: return ref element45;
                    case 46: return ref element46;
                    case 47: return ref element47;
                    case 48: return ref element48;
                    case 49: return ref element49;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(50)]
    public struct InlineArray50<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray100<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;
        private T element32, element33, element34, element35, element36, element37, element38, element39;
        private T element40, element41, element42, element43, element44, element45, element46, element47;
        private T element48, element49, element50, element51, element52, element53, element54, element55;
        private T element56, element57, element58, element59, element60, element61, element62, element63;
        private T element64, element65, element66, element67, element68, element69, element70, element71;
        private T element72, element73, element74, element75, element76, element77, element78, element79;
        private T element80, element81, element82, element83, element84, element85, element86, element87;
        private T element88, element89, element90, element91, element92, element93, element94, element95;
        private T element96, element97, element98, element99;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    case 32: return ref element32;
                    case 33: return ref element33;
                    case 34: return ref element34;
                    case 35: return ref element35;
                    case 36: return ref element36;
                    case 37: return ref element37;
                    case 38: return ref element38;
                    case 39: return ref element39;
                    case 40: return ref element40;
                    case 41: return ref element41;
                    case 42: return ref element42;
                    case 43: return ref element43;
                    case 44: return ref element44;
                    case 45: return ref element45;
                    case 46: return ref element46;
                    case 47: return ref element47;
                    case 48: return ref element48;
                    case 49: return ref element49;
                    case 50: return ref element50;
                    case 51: return ref element51;
                    case 52: return ref element52;
                    case 53: return ref element53;
                    case 54: return ref element54;
                    case 55: return ref element55;
                    case 56: return ref element56;
                    case 57: return ref element57;
                    case 58: return ref element58;
                    case 59: return ref element59;
                    case 60: return ref element60;
                    case 61: return ref element61;
                    case 62: return ref element62;
                    case 63: return ref element63;
                    case 64: return ref element64;
                    case 65: return ref element65;
                    case 66: return ref element66;
                    case 67: return ref element67;
                    case 68: return ref element68;
                    case 69: return ref element69;
                    case 70: return ref element70;
                    case 71: return ref element71;
                    case 72: return ref element72;
                    case 73: return ref element73;
                    case 74: return ref element74;
                    case 75: return ref element75;
                    case 76: return ref element76;
                    case 77: return ref element77;
                    case 78: return ref element78;
                    case 79: return ref element79;
                    case 80: return ref element80;
                    case 81: return ref element81;
                    case 82: return ref element82;
                    case 83: return ref element83;
                    case 84: return ref element84;
                    case 85: return ref element85;
                    case 86: return ref element86;
                    case 87: return ref element87;
                    case 88: return ref element88;
                    case 89: return ref element89;
                    case 90: return ref element90;
                    case 91: return ref element91;
                    case 92: return ref element92;
                    case 93: return ref element93;
                    case 94: return ref element94;
                    case 95: return ref element95;
                    case 96: return ref element96;
                    case 97: return ref element97;
                    case 98: return ref element98;
                    case 99: return ref element99;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(100)]
    public struct InlineArray100<T>
    {
        private T t;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct InlineArray200<T>
    {
        private T element0, element1, element2, element3, element4, element5, element6, element7;
        private T element8, element9, element10, element11, element12, element13, element14, element15;
        private T element16, element17, element18, element19, element20, element21, element22, element23;
        private T element24, element25, element26, element27, element28, element29, element30, element31;
        private T element32, element33, element34, element35, element36, element37, element38, element39;
        private T element40, element41, element42, element43, element44, element45, element46, element47;
        private T element48, element49, element50, element51, element52, element53, element54, element55;
        private T element56, element57, element58, element59, element60, element61, element62, element63;
        private T element64, element65, element66, element67, element68, element69, element70, element71;
        private T element72, element73, element74, element75, element76, element77, element78, element79;
        private T element80, element81, element82, element83, element84, element85, element86, element87;
        private T element88, element89, element90, element91, element92, element93, element94, element95;
        private T element96, element97, element98, element99, element100, element101, element102, element103;
        private T element104, element105, element106, element107, element108, element109, element110, element111;
        private T element112, element113, element114, element115, element116, element117, element118, element119;
        private T element120, element121, element122, element123, element124, element125, element126, element127;
        private T element128, element129, element130, element131, element132, element133, element134, element135;
        private T element136, element137, element138, element139, element140, element141, element142, element143;
        private T element144, element145, element146, element147, element148, element149, element150, element151;
        private T element152, element153, element154, element155, element156, element157, element158, element159;
        private T element160, element161, element162, element163, element164, element165, element166, element167;
        private T element168, element169, element170, element171, element172, element173, element174, element175;
        private T element176, element177, element178, element179, element180, element181, element182, element183;
        private T element184, element185, element186, element187, element188, element189, element190, element191;
        private T element192, element193, element194, element195, element196, element197, element198, element199;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref T this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return ref element0;
                    case 1: return ref element1;
                    case 2: return ref element2;
                    case 3: return ref element3;
                    case 4: return ref element4;
                    case 5: return ref element5;
                    case 6: return ref element6;
                    case 7: return ref element7;
                    case 8: return ref element8;
                    case 9: return ref element9;
                    case 10: return ref element10;
                    case 11: return ref element11;
                    case 12: return ref element12;
                    case 13: return ref element13;
                    case 14: return ref element14;
                    case 15: return ref element15;
                    case 16: return ref element16;
                    case 17: return ref element17;
                    case 18: return ref element18;
                    case 19: return ref element19;
                    case 20: return ref element20;
                    case 21: return ref element21;
                    case 22: return ref element22;
                    case 23: return ref element23;
                    case 24: return ref element24;
                    case 25: return ref element25;
                    case 26: return ref element26;
                    case 27: return ref element27;
                    case 28: return ref element28;
                    case 29: return ref element29;
                    case 30: return ref element30;
                    case 31: return ref element31;
                    case 32: return ref element32;
                    case 33: return ref element33;
                    case 34: return ref element34;
                    case 35: return ref element35;
                    case 36: return ref element36;
                    case 37: return ref element37;
                    case 38: return ref element38;
                    case 39: return ref element39;
                    case 40: return ref element40;
                    case 41: return ref element41;
                    case 42: return ref element42;
                    case 43: return ref element43;
                    case 44: return ref element44;
                    case 45: return ref element45;
                    case 46: return ref element46;
                    case 47: return ref element47;
                    case 48: return ref element48;
                    case 49: return ref element49;
                    case 50: return ref element50;
                    case 51: return ref element51;
                    case 52: return ref element52;
                    case 53: return ref element53;
                    case 54: return ref element54;
                    case 55: return ref element55;
                    case 56: return ref element56;
                    case 57: return ref element57;
                    case 58: return ref element58;
                    case 59: return ref element59;
                    case 60: return ref element60;
                    case 61: return ref element61;
                    case 62: return ref element62;
                    case 63: return ref element63;
                    case 64: return ref element64;
                    case 65: return ref element65;
                    case 66: return ref element66;
                    case 67: return ref element67;
                    case 68: return ref element68;
                    case 69: return ref element69;
                    case 70: return ref element70;
                    case 71: return ref element71;
                    case 72: return ref element72;
                    case 73: return ref element73;
                    case 74: return ref element74;
                    case 75: return ref element75;
                    case 76: return ref element76;
                    case 77: return ref element77;
                    case 78: return ref element78;
                    case 79: return ref element79;
                    case 80: return ref element80;
                    case 81: return ref element81;
                    case 82: return ref element82;
                    case 83: return ref element83;
                    case 84: return ref element84;
                    case 85: return ref element85;
                    case 86: return ref element86;
                    case 87: return ref element87;
                    case 88: return ref element88;
                    case 89: return ref element89;
                    case 90: return ref element90;
                    case 91: return ref element91;
                    case 92: return ref element92;
                    case 93: return ref element93;
                    case 94: return ref element94;
                    case 95: return ref element95;
                    case 96: return ref element96;
                    case 97: return ref element97;
                    case 98: return ref element98;
                    case 99: return ref element99;
                    case 100: return ref element100;
                    case 101: return ref element101;
                    case 102: return ref element102;
                    case 103: return ref element103;
                    case 104: return ref element104;
                    case 105: return ref element105;
                    case 106: return ref element106;
                    case 107: return ref element107;
                    case 108: return ref element108;
                    case 109: return ref element109;
                    case 110: return ref element110;
                    case 111: return ref element111;
                    case 112: return ref element112;
                    case 113: return ref element113;
                    case 114: return ref element114;
                    case 115: return ref element115;
                    case 116: return ref element116;
                    case 117: return ref element117;
                    case 118: return ref element118;
                    case 119: return ref element119;
                    case 120: return ref element120;
                    case 121: return ref element121;
                    case 122: return ref element122;
                    case 123: return ref element123;
                    case 124: return ref element124;
                    case 125: return ref element125;
                    case 126: return ref element126;
                    case 127: return ref element127;
                    case 128: return ref element128;
                    case 129: return ref element129;
                    case 130: return ref element130;
                    case 131: return ref element131;
                    case 132: return ref element132;
                    case 133: return ref element133;
                    case 134: return ref element134;
                    case 135: return ref element135;
                    case 136: return ref element136;
                    case 137: return ref element137;
                    case 138: return ref element138;
                    case 139: return ref element139;
                    case 140: return ref element140;
                    case 141: return ref element141;
                    case 142: return ref element142;
                    case 143: return ref element143;
                    case 144: return ref element144;
                    case 145: return ref element145;
                    case 146: return ref element146;
                    case 147: return ref element147;
                    case 148: return ref element148;
                    case 149: return ref element149;
                    case 150: return ref element150;
                    case 151: return ref element151;
                    case 152: return ref element152;
                    case 153: return ref element153;
                    case 154: return ref element154;
                    case 155: return ref element155;
                    case 156: return ref element156;
                    case 157: return ref element157;
                    case 158: return ref element158;
                    case 159: return ref element159;
                    case 160: return ref element160;
                    case 161: return ref element161;
                    case 162: return ref element162;
                    case 163: return ref element163;
                    case 164: return ref element164;
                    case 165: return ref element165;
                    case 166: return ref element166;
                    case 167: return ref element167;
                    case 168: return ref element168;
                    case 169: return ref element169;
                    case 170: return ref element170;
                    case 171: return ref element171;
                    case 172: return ref element172;
                    case 173: return ref element173;
                    case 174: return ref element174;
                    case 175: return ref element175;
                    case 176: return ref element176;
                    case 177: return ref element177;
                    case 178: return ref element178;
                    case 179: return ref element179;
                    case 180: return ref element180;
                    case 181: return ref element181;
                    case 182: return ref element182;
                    case 183: return ref element183;
                    case 184: return ref element184;
                    case 185: return ref element185;
                    case 186: return ref element186;
                    case 187: return ref element187;
                    case 188: return ref element188;
                    case 189: return ref element189;
                    case 190: return ref element190;
                    case 191: return ref element191;
                    case 192: return ref element192;
                    case 193: return ref element193;
                    case 194: return ref element194;
                    case 195: return ref element195;
                    case 196: return ref element196;
                    case 197: return ref element197;
                    case 198: return ref element198;
                    case 199: return ref element199;
                    default: throw new global::System.IndexOutOfRangeException();
                }
            }
        }
    }
#else
    [System.Runtime.CompilerServices.InlineArray(200)]
    public struct InlineArray200<T>
    {
        private T t;
    }
#endif
}
