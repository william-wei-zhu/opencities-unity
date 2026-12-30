using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenCities
{
    /// <summary>A small JSON reader. City files are mostly long lists of numbers, so those are kept as plain numbers and not as objects.</summary>
    internal sealed class Json
    {
        static readonly double[] NoNumbers = new double[0];
        static readonly Json[] NoItems = new Json[0];
        // After the lists above, because it holds them.
        static readonly Json Nothing = new Json();

        Dictionary<string, Json> fields;
        /// <summary>The numbers of a list. An item that isn't a number counts as 0 here.</summary>
        public double[] Numbers { get; private set; } = NoNumbers;
        Json[] items;
        string text;
        double number;
        bool isNumber, isTrue;

        public bool Exists => this != Nothing;
        public bool IsTrue => isTrue;
        public int Count => Numbers.Length;
        public IEnumerable<KeyValuePair<string, Json>> Fields => fields ?? new Dictionary<string, Json>();
        public Json this[string name] => fields != null && fields.TryGetValue(name, out var own) ? own : Nothing;
        /// <summary>An item of a list that holds more than numbers.</summary>
        public Json this[int i] => items != null && i < items.Length && items[i] != null ? items[i] : Nothing;
        /// <summary>The items of a list of lists or objects. A list of only numbers has none.</summary>
        public Json[] Items => items ?? NoItems;
        public string Text(string otherwise = null) => text ?? otherwise;
        public double Number(double otherwise = 0) => isNumber ? number : otherwise;

        public static Json Parse(string source)
        {
            int at = 0;
            var all = Read(source, ref at);
            Skip(source, ref at);
            if (at != source.Length) throw new FormatException("The file goes on after its end.");
            return all;
        }

        static void Skip(string s, ref int at) { while (at < s.Length && s[at] <= ' ') at++; }

        static Json Read(string s, ref int at)
        {
            Skip(s, ref at);
            if (at >= s.Length) throw new FormatException("The file ends too early.");
            char c = s[at];
            if (c == '{')
            {
                var own = new Dictionary<string, Json>();
                at++;
                Skip(s, ref at);
                if (Is(s, at, '}')) { at++; return new Json { fields = own }; }
                while (true)
                {
                    Skip(s, ref at);
                    string name = ReadText(s, ref at);
                    Skip(s, ref at);
                    Expect(s, ref at, ':');
                    own[name] = Read(s, ref at);
                    Skip(s, ref at);
                    if (Is(s, at, ',')) { at++; continue; }
                    Expect(s, ref at, '}');
                    return new Json { fields = own };
                }
            }
            if (c == '[') return ReadList(s, ref at);
            if (c == '"') return new Json { text = ReadText(s, ref at) };
            if (Word(s, ref at, "true")) return new Json { isTrue = true };
            if (Word(s, ref at, "false")) return new Json();
            if (Word(s, ref at, "null")) return Nothing;
            return new Json { number = ReadNumber(s, ref at), isNumber = true };
        }

        static Json ReadList(string s, ref int at)
        {
            var numbers = new List<double>();
            List<Json> others = null;
            at++;
            Skip(s, ref at);
            if (Is(s, at, ']')) { at++; return new Json(); }
            while (true)
            {
                Skip(s, ref at);
                if (at < s.Length && (s[at] == '-' || (s[at] >= '0' && s[at] <= '9')))
                {
                    numbers.Add(ReadNumber(s, ref at));
                    others?.Add(null);
                }
                else
                {
                    if (others == null) { others = new List<Json>(); for (int i = 0; i < numbers.Count; i++) others.Add(null); }
                    others.Add(Read(s, ref at));
                    numbers.Add(0);
                }
                Skip(s, ref at);
                if (Is(s, at, ',')) { at++; continue; }
                Expect(s, ref at, ']');
                return new Json { Numbers = numbers.ToArray(), items = others?.ToArray() };
            }
        }

        static bool Is(string s, int at, char c) => at < s.Length && s[at] == c;
        static void Expect(string s, ref int at, char c)
        {
            if (!Is(s, at, c)) throw new FormatException($"Expected {c} at {at}.");
            at++;
        }
        static bool Word(string s, ref int at, string word)
        {
            if (string.CompareOrdinal(s, at, word, 0, word.Length) != 0) return false;
            at += word.Length;
            return true;
        }

        static double ReadNumber(string s, ref int at)
        {
            int from = at;
            bool minus = Is(s, at, '-');
            if (minus) at++;
            long whole = 0, scale = 1;
            int digits = 0;
            for (; at < s.Length && s[at] >= '0' && s[at] <= '9'; at++, digits++) if (digits < 17) whole = whole * 10 + (s[at] - '0');
            if (Is(s, at, '.')) for (at++; at < s.Length && s[at] >= '0' && s[at] <= '9'; at++, digits++) if (digits < 17) { whole = whole * 10 + (s[at] - '0'); scale *= 10; }
            if (digits == 0) throw new FormatException($"Unexpected character at {from}.");
            bool power = at < s.Length && (s[at] == 'e' || s[at] == 'E');
            if (!power && digits < 17) return (minus ? -1.0 : 1.0) * whole / scale;
            // Rare: a very long number, or one with an exponent.
            if (power) for (at++; at < s.Length && (s[at] == '-' || s[at] == '+' || (s[at] >= '0' && s[at] <= '9'));) at++;
            return double.Parse(s.Substring(from, at - from), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string ReadText(string s, ref int at)
        {
            Expect(s, ref at, '"');
            int from = at;
            while (at < s.Length && s[at] != '"' && s[at] != '\\') at++;
            if (Is(s, at, '"')) return s.Substring(from, at++ - from);
            var own = new StringBuilder(s, from, at - from, Math.Max(16, (at - from) * 2));
            while (at < s.Length)
            {
                char c = s[at++];
                if (c == '"') return own.ToString();
                if (c != '\\') { own.Append(c); continue; }
                if (at >= s.Length) break;
                c = s[at++];
                switch (c)
                {
                    case 'n': own.Append('\n'); break;
                    case 't': own.Append('\t'); break;
                    case 'r': own.Append('\r'); break;
                    case 'b': own.Append('\b'); break;
                    case 'f': own.Append('\f'); break;
                    case 'u':
                        if (at + 4 > s.Length) throw new FormatException("A text ends too early.");
                        own.Append((char)int.Parse(s.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        at += 4;
                        break;
                    default: own.Append(c); break;
                }
            }
            throw new FormatException("A text has no end.");
        }
    }
}
