namespace VmSemantics
{
    public static class SpanCases
    {
        private struct Tile { public int Id; public object Tag; }

        public static int Validate()
        {
            int[] numbers = [1, 2, 3, 4, 5];
            Span<int> all = numbers;
            Span<int> middle = all.Slice(1, 3);
            ref int first = ref middle[0];
            first = 22;
            if (numbers[1] != 22 || middle.IsEmpty || middle.Length != 3)
            {
                throw new Exception("slice detached");
            }

            all.Slice(0, 4).CopyTo(all.Slice(1));
            if (numbers[1] != 1 || numbers[2] != 22 || numbers[4] != 4)
            {
                throw new Exception("forward overlap");
            }

            ((ReadOnlySpan<int>)all.Slice(2)).CopyTo(all);
            if (numbers[0] != 22 || numbers[1] != 3 || numbers[2] != 4)
            {
                throw new Exception("reverse overlap");
            }

            if (all.TryCopyTo(all.Slice(1)) || all[0] != 22)
            {
                throw new Exception("short destination");
            }

            try { all.CopyTo(all.Slice(1)); throw new Exception("copy accepted short destination"); }
            catch (ArgumentException) { }
            try { _ = middle[-1]; throw new Exception("negative index"); }
            catch (IndexOutOfRangeException) { }
            try { _ = all.Slice(3, int.MaxValue); throw new Exception("bad slice length"); }
            catch (ArgumentOutOfRangeException) { }
            if (!default(Span<int>).IsEmpty || !ReadOnlySpan<int>.Empty.TryCopyTo(all) ||
                all.Slice(all.Length, 0).ToArray().Length != 0)
            {
                throw new Exception("empty view");
            }

            object tag = new object();
            var tile = new Tile { Id = 7, Tag = tag };
            var tiles = new Tile[3];
            var view = tiles.AsSpan();
            view.Fill(tile);
            tile.Id = 12;
            view[1].Id = 9;
            if (view[0].Id != 7 || tiles[1].Id != 9 || !ReferenceEquals(view[2].Tag, tag))
            {
                throw new Exception("structure or reference identity was lost");
            }

            Tile[] copies = ((ReadOnlySpan<Tile>)view).ToArray();
            copies[1].Id = 1;
            view.Slice(2).Clear();
            if (tiles[1].Id != 9 || tiles[2].Tag != null || tiles[2].Id != 0)
            {
                throw new Exception("clear or value copy");
            }

            object[] covariant = new string[] { "a" };
            ReadOnlySpan<object> valid = new ReadOnlySpan<object>(covariant);
            if ((string)valid[0] != "a")
            {
                throw new Exception("readonly covariance");
            }

            try { _ = new Span<object>(covariant); throw new Exception("writable covariance"); }
            catch (ArrayTypeMismatchException) { }

            ReadOnlySpan<char> text = "甲x乙".AsSpan(0, 2);
            var chars = new char[2];
            text.CopyTo(chars);
            chars.AsSpan().Slice(1).Fill('丙');
            if (new string(text) != "甲x" || text.ToString() != "甲x" || chars.AsSpan().ToString() != "甲丙" || text[0] != '甲')
            {
                throw new Exception("UTF-16 views");
            }

            var full = "xyz";
            if (ReferenceEquals(full, full.AsSpan().ToString()))
            {
                throw new Exception("span.ToString must create a string");
            }

            Span<int> local = stackalloc int[4];
            local.Fill(11);
            local[2] = 50;
            local.Slice(1, 2).CopyTo(local.Slice(2, 2));
            if (local[3] != 50 || local[2] != 11)
            {
                throw new Exception("stack span overlap");
            }

            ReadOnlySpan<int> data = [3, -4, 5, int.MaxValue];
            var it = data.GetEnumerator();
            if (!it.MoveNext() || it.Current != 3)
            {
                throw new Exception("literal or enumerator");
            }

            var independent = it;
            if (!independent.MoveNext() || independent.Current != -4 || it.Current != 3)
            {
                throw new Exception("enumerator was aliased");
            }

            ReadOnlySpan<byte> utf8 = "甲"u8;
            if (utf8.Length != 3 || utf8[0] != 0xe7)
            {
                throw new Exception("UTF-8 static data");
            }

            int single = 1;
            Span<int> one = new(ref single);
            one[0] = 19;
            if (single != 19)
            {
                throw new Exception("scalar byref span");
            }

            ReadOnlySpan<object> args = new object[] { 2, 3, 4, 5 };
            if (string.Format(null, "{3}{0}", args) != "52")
            {
                throw new Exception("read-only span formatting");
            }

            InvalidRawElement();
            return local[3] + view[1].Id;
        }

        private static unsafe void InvalidRawElement()
        {
            try { _ = new Span<Tile>((void*)0, 0); throw new Exception("reference-containing raw span was accepted"); }
            catch (ArgumentException) { }
        }
    }
}
