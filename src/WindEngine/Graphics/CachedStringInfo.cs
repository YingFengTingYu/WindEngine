using System;

namespace WindEngine
{
    public class CachedStringInfo
    {
        public readonly string[] Strings;
        public readonly Vector2[] StringDimensions;
        public CachedStringInfo(string[] substrings, Func<string, Vector2> measureString, float scaleY)
        {
            this.Strings = substrings;
            this.StringDimensions = new Vector2[this.Strings.Length];
            for (int i = 0; i < this.Strings.Length; i++)
            {
                this.StringDimensions[i] = measureString(this.Strings[i]);
                this.StringDimensions[i].Y *= scaleY;
            }
        }

        public override int GetHashCode()
        {
            return this.Strings.GetHashCode();
        }
    }
}
