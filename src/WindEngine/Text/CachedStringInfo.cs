using System;

namespace WindEngine.Text
{
    public class CachedStringInfo
    {
        public readonly string[] Strings;
        public readonly Vector2[] StringDimensions;
        /// <summary>The positioned layout returned by TrueTypeFont.GetWordWrappedSubStrings.</summary>
        public TextLayout? Layout { get; }

        internal CachedStringInfo(TextLayout layout)
        {
            Layout = layout;
            Strings = new string[layout.Lines.Count];
            StringDimensions = new Vector2[layout.Lines.Count];
            for (int i = 0; i < layout.Lines.Count; i++)
            {
                var line = layout.Lines[i];
                Strings[i] = line.Text;
                StringDimensions[i] = new(line.Width, layout.LineHeight);
            }
        }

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
