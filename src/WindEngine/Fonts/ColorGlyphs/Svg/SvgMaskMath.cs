using System.Globalization;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgMasks;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static class SvgMaskMath
{
    internal enum MaskNumericUnit { Number, Length, Angle, Percentage }

    // Products add dimension exponents, divisions subtract them, and sums require matching types.
    internal readonly record struct MaskNumericType(int Length, int Angle, int Percent, MaskNumericUnit Hint = MaskNumericUnit.Number)
    {
        internal static MaskNumericType Of(MaskNumericUnit unit) => unit switch
        {
            MaskNumericUnit.Length => new(1, 0, 0),
            MaskNumericUnit.Angle => new(0, 1, 0),
            MaskNumericUnit.Percentage => new(0, 0, 1),
            _ => default
        };

        internal MaskNumericType WithHint(MaskNumericUnit hint) => hint switch
        {
            MaskNumericUnit.Length => new(Length + Percent, Angle, 0, hint),
            MaskNumericUnit.Angle => new(Length, Angle + Percent, 0, hint),
            _ => this
        };
    }

    internal readonly record struct MaskNumeric(MaskNumericType Type, double Constant, Func<double, double> Expression = null, int Depth = 0)
    {
        internal double Resolve(double basis) => Expression == null ? Constant : Expression(basis);
    }

    internal static bool IsMaskCalculation(string value) => value.StartsWith("calc(", StringComparison.OrdinalIgnoreCase);

    internal static MaskLength ParseMaskMeasurement(string value, MaskNumericUnit unit, bool allowPercentage)
    {
        bool calculation = IsMaskCalculation(value);
        var hint = allowPercentage ? unit : MaskNumericUnit.Number;
        var parser = new MaskCalculationParser(value, hint);
        var number = parser.Read(calculation);
        var type = number.Type with { Hint = MaskNumericUnit.Number };
        if (!calculation && type == default && number.Constant == 0) return default;

        if (type == MaskNumericType.Of(unit) && (number.Type.Hint == MaskNumericUnit.Number || number.Type.Hint == hint))
            return number.Expression == null ? new(0, MaskFloat(number.Constant)) : new(0, 0, number.Expression);
        if (allowPercentage && type == MaskNumericType.Of(MaskNumericUnit.Percentage))
            return number.Expression == null ? new(MaskFloat(number.Constant), 0) : new(0, 0, basis => basis * number.Resolve(basis));
        throw new Unsupported();
    }

    internal static float MaskFloat(double value)
    {
        float result = (float)value;
        if (!float.IsFinite(result)) throw new Unsupported();
        return result;
    }

    private static MaskNumeric ApplyMaskOperator(MaskNumeric left, MaskNumeric right, char operation, MaskNumericUnit context)
    {
        var hint = left.Type.Hint == MaskNumericUnit.Number ? right.Type.Hint : left.Type.Hint;
        bool sum = operation is '+' or '-';
        if (sum && left.Type != right.Type && hint == MaskNumericUnit.Number) hint = context;
        if (hint != MaskNumericUnit.Number)
        {
            left = ApplyMaskPercentHint(left, hint);
            right = ApplyMaskPercentHint(right, hint);
        }

        MaskNumericType type;
        if (sum)
        {
            if (left.Type != right.Type) throw new Unsupported();
            type = left.Type;
        }
        else
        {
            int sign = operation == '/' ? -1 : 1;
            type = new(left.Type.Length + sign * right.Type.Length, left.Type.Angle + sign * right.Type.Angle,
                left.Type.Percent + sign * right.Type.Percent, hint);
        }

        if (left.Expression == null && right.Expression == null)
            return new(type, Calculate(left.Constant, right.Constant, operation));
        int depth = Math.Max(left.Depth, right.Depth) + 1;
        if (depth > 128) throw new Unsupported();
        return new(type, 0, basis => Calculate(left.Resolve(basis), right.Resolve(basis), operation), depth);

        static double Calculate(double a, double b, char operation)
        {
            double value = operation switch
            {
                '+' => a + b,
                '-' => a - b,
                '*' => a * b,
                _ => a / b
            };
            if (!double.IsFinite(value)) throw new Unsupported();
            return value;
        }
    }

    private static MaskNumeric ApplyMaskPercentHint(MaskNumeric value, MaskNumericUnit hint)
    {
        if (value.Type.Hint == hint) return value;
        if (value.Type.Hint != MaskNumericUnit.Number) throw new Unsupported();
        var type = value.Type.WithHint(hint);
        if (value.Type.Percent == 0) return value with { Type = type };

        // A percentage stays in its own unit until a mixed sum needs the property-specific basis.
        // This lets like percentages cancel in a ratio even when the used basis is zero.
        int depth = value.Depth + 1;
        if (depth > 128) throw new Unsupported();
        return new(type, 0, basis => value.Resolve(basis) * Math.Pow(basis, value.Type.Percent), depth);
    }

    internal ref struct MaskCalculationParser
    {
        private readonly ReadOnlySpan<char> source;
        private readonly MaskNumericUnit hint;
        private int index;
        private int terms;

        internal MaskCalculationParser(ReadOnlySpan<char> source, MaskNumericUnit hint)
        {
            this.source = source;
            this.hint = hint;
        }

        internal MaskNumeric Read(bool calculation)
        {
            var value = calculation ? ReadValue(0) : ReadLiteral();
            if (index != source.Length) throw new Unsupported();
            return value;
        }

        private MaskNumeric ReadSum(int depth)
        {
            var left = ReadProduct(depth);
            while (true)
            {
                int previous = index;
                SkipWhitespace();
                char next = Current;
                if (next is not ('+' or '-'))
                {
                    index = previous;
                    return left;
                }
                if (index == previous) throw new Unsupported();
                index++;
                int operatorEnd = index;
                SkipWhitespace();
                if (index == operatorEnd) throw new Unsupported();
                left = ApplyMaskOperator(left, ReadProduct(depth), next, hint);
            }
        }

        private MaskNumeric ReadProduct(int depth)
        {
            var left = ReadValue(depth);
            while (true)
            {
                int previous = index;
                SkipWhitespace();
                char next = Current;
                if (next is not ('*' or '/'))
                {
                    index = previous;
                    return left;
                }
                index++;
                left = ApplyMaskOperator(left, ReadValue(depth), next, hint);
            }
        }

        private MaskNumeric ReadValue(int depth)
        {
            SkipWhitespace();
            if (source[index..].StartsWith("calc(", StringComparison.OrdinalIgnoreCase)) index += 5;
            else if (Current == '(') index++;
            else return ReadLiteral();

            if (depth >= 64) throw new Unsupported();
            var result = ReadSum(depth + 1);
            SkipWhitespace();
            if (Current != ')') throw new Unsupported();
            index++;
            return result;
        }

        private MaskNumeric ReadLiteral()
        {
            if (++terms > WorkLimit) throw new Unsupported();
            int start = index;
            if (Current is '+' or '-') index++;
            int digits = ReadDigits();
            if (Current == '.' && index + 1 < source.Length && BclCompat.IsAsciiDigit(BclCompat.ReadAt(source,index + 1)))
            {
                index++;
                digits += ReadDigits();
            }
            if (digits == 0) throw new Unsupported();

            if (Current is 'e' or 'E')
            {
                int exponent = index++;
                if (Current is '+' or '-') index++;
                if (ReadDigits() == 0) index = exponent;
            }
            if (!double.TryParse(source[start..index], NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                !double.IsFinite(number)) throw new Unsupported();

            int unitStart = index;
            if (Current == '%') index++;
            else while (BclCompat.IsAsciiLetter(Current)) index++;
            var unit = source[unitStart..index].ToString().ToLowerInvariant();
            var (kind, scale) = unit switch
            {
                "" => (MaskNumericUnit.Number, 1d),
                "%" => (MaskNumericUnit.Percentage, .01),
                "px" => (MaskNumericUnit.Length, 1),
                "in" => (MaskNumericUnit.Length, 96),
                "cm" => (MaskNumericUnit.Length, 96 / 2.54),
                "mm" => (MaskNumericUnit.Length, 96 / 25.4),
                "q" => (MaskNumericUnit.Length, 96 / 101.6),
                "pt" => (MaskNumericUnit.Length, 96 / 72d),
                "pc" => (MaskNumericUnit.Length, 16),
                "deg" => (MaskNumericUnit.Angle, 1 / 360d),
                "grad" => (MaskNumericUnit.Angle, 1 / 400d),
                "rad" => (MaskNumericUnit.Angle, 1 / BclCompat.Tau),
                "turn" => (MaskNumericUnit.Angle, 1),
                _ => throw new Unsupported()
            };
            double value = number * scale;
            if (!double.IsFinite(value)) throw new Unsupported();
            return new(MaskNumericType.Of(kind), value);
        }

        private int ReadDigits()
        {
            int start = index;
            while (BclCompat.IsAsciiDigit(Current)) index++;
            return index - start;
        }

        private void SkipWhitespace()
        {
            while (Current is ' ' or '\t' or '\n' or '\r' or '\f') index++;
        }

        private char Current => index < source.Length ? BclCompat.ReadAt(source,index) : '\0';
    }
}
