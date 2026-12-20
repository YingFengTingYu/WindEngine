#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;

namespace WindEngine.Input
{
    public /*internal*/ struct TextCharacter
    {
        public TextCharacter(char c)
        {
            this.ValueType = c;
        }

        public static bool operator ==(TextCharacter a, KeyCode b)
        {
            return (uint)b == a.ValueType;
        }

        public static bool operator !=(TextCharacter a, KeyCode b)
        {
            return (uint)b != a.ValueType;
        }

        public static bool operator ==(TextCharacter a, uint b)
        {
            return b == a.ValueType;
        }

        public static bool operator !=(TextCharacter a, uint b)
        {
            return b != a.ValueType;
        }

        public static bool operator ==(TextCharacter a, char b)
        {
            return b == a.ValueType;
        }

        public static bool operator !=(TextCharacter a, char b)
        {
            return b != a.ValueType;
        }

        public static bool operator ==(TextCharacter a, TextCharacter b)
        {
            return b.ValueType == a.ValueType;
        }

        public static bool operator !=(TextCharacter a, TextCharacter b)
        {
            return b.ValueType != a.ValueType;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj switch
            {
                TextCharacter sexyChar => sexyChar.ValueType == this.ValueType,
                KeyCode keyCode => (uint)keyCode == this.ValueType,
                char chr => chr == this.ValueType,
                uint chrU => chrU == this.ValueType,
                _ => false
            };
        }

        public override int GetHashCode()
        {
            return this.ValueType.GetHashCode();
        }

        public override string ToString()
        {
            return this.ValueType.ToString();
        }

        public static implicit operator char(TextCharacter value)
        {
            return value.ValueType;
        }

        public char ValueType;
    }
}
