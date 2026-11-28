using NVorbis.Contracts;
using System;
using System.Collections.Generic;

namespace NVorbis
{
    class Huffman : IHuffman, IComparer<HuffmanListNode>
    {
        const int MAX_TABLE_BITS = 10;
        public int TableBits { get; private set; }
        public IReadOnlyList<HuffmanListNode> PrefixTree { get; private set; }
        public IReadOnlyList<HuffmanListNode> OverflowList { get; private set; }

        public void GenerateTable(IReadOnlyList<int> values, int[] lengthList, int[] codeList)
        {
            // Short codes fill disjoint slots in a valid Vorbis codebook. Only
            // overflow codes need ordering for the linear fallback decoder.
            var maxLen = 0;
            for (int i = 0; i < lengthList.Length; i++)
            {
                if (lengthList[i] > maxLen)
                {
                    maxLen = lengthList[i];
                }
            }

            var tableBits = Math.Min(maxLen, MAX_TABLE_BITS);
            var prefixList = new HuffmanListNode[1 << tableBits];
            List<HuffmanListNode> overflowList = null;
            for (int i = 0; i < lengthList.Length; i++)
            {
                var itemBits = lengthList[i];
                if (itemBits <= 0)
                {
                    continue;
                }

                var item = new HuffmanListNode
                {
                    Value = values[i],
                    Length = itemBits,
                    Bits = codeList[i],
                    Mask = (1 << itemBits) - 1,
                };
                if (itemBits > tableBits)
                {
                    if (overflowList == null)
                    {
                        overflowList = new List<HuffmanListNode>();
                    }

                    overflowList.Add(item);
                }
                else
                {
                    var maxVal = 1 << (tableBits - itemBits);
                    for (int j = 0; j < maxVal; j++)
                    {
                        prefixList[(j << itemBits) | item.Bits] = item;
                    }
                }
            }

            if (overflowList != null)
            {
                overflowList.Sort(this);
            }

            TableBits = tableBits;
            PrefixTree = prefixList;
            OverflowList = overflowList;
        }

        int IComparer<HuffmanListNode>.Compare(HuffmanListNode x, HuffmanListNode y)
        {
            var len = x.Length - y.Length;
            if (len == 0)
            {
                return x.Bits - y.Bits;
            }

            return len;
        }
    }
}
