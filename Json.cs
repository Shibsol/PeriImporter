using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PeriImporter
{
    public class Json
    {
        public Dictionary<string, Json> Obj;
        public List<Json> Arr;
        public string Str;
        public double Num;
        public bool Bool;
        public bool IsNull = true;

        public Json this[string key]
        {
            get
            {
                if (Obj != null && Obj.TryGetValue(key, out var v)) return v;
                return null;
            }
        }

        public Json this[int i]
        {
            get
            {
                if (Arr != null && i >= 0 && i < Arr.Count) return Arr[i];
                return null;
            }
        }

        public int Count => Arr?.Count ?? 0;
        public int Int => (int)Math.Round(Num);
        public float Float => (float)Num;

        public static float[] Floats(Json j)
        {
            if (j?.Arr == null) return new float[0];
            var r = new float[j.Arr.Count];
            for (int i = 0; i < r.Length; i++) r[i] = j.Arr[i].Float;
            return r;
        }

        public static int[] Ints(Json j)
        {
            if (j?.Arr == null) return new int[0];
            var r = new int[j.Arr.Count];
            for (int i = 0; i < r.Length; i++) r[i] = j.Arr[i].Int;
            return r;
        }

        public static Json Parse(string s)
        {
            int p = 0;
            var v = ParseValue(s, ref p);
            return v;
        }

        static void Ws(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
        }

        static Json ParseValue(string s, ref int p)
        {
            Ws(s, ref p);
            if (p >= s.Length) throw new FormatException("json: eof");
            char c = s[p];
            if (c == '{') return ParseObj(s, ref p);
            if (c == '[') return ParseArr(s, ref p);
            if (c == '"') { var j = new Json { IsNull = false, Str = ParseStr(s, ref p) }; return j; }
            if (c == 't') { p += 4; return new Json { IsNull = false, Bool = true }; }
            if (c == 'f') { p += 5; return new Json { IsNull = false, Bool = false }; }
            if (c == 'n') { p += 4; return new Json(); }
            int start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '-' || s[p] == '+' || s[p] == '.' || s[p] == 'e' || s[p] == 'E')) p++;
            var num = new Json { IsNull = false };
            double.TryParse(s.Substring(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture, out num.Num);
            return num;
        }

        static Json ParseObj(string s, ref int p)
        {
            var j = new Json { IsNull = false, Obj = new Dictionary<string, Json>() };
            p++; // {
            Ws(s, ref p);
            if (p < s.Length && s[p] == '}') { p++; return j; }
            while (p < s.Length)
            {
                Ws(s, ref p);
                string k = ParseStr(s, ref p);
                Ws(s, ref p);
                if (p < s.Length && s[p] == ':') p++;
                j.Obj[k] = ParseValue(s, ref p);
                Ws(s, ref p);
                if (p < s.Length && s[p] == ',') { p++; continue; }
                if (p < s.Length && s[p] == '}') { p++; break; }
                break;
            }
            return j;
        }

        static Json ParseArr(string s, ref int p)
        {
            var j = new Json { IsNull = false, Arr = new List<Json>() };
            p++; // [
            Ws(s, ref p);
            if (p < s.Length && s[p] == ']') { p++; return j; }
            while (p < s.Length)
            {
                j.Arr.Add(ParseValue(s, ref p));
                Ws(s, ref p);
                if (p < s.Length && s[p] == ',') { p++; continue; }
                if (p < s.Length && s[p] == ']') { p++; break; }
                break;
            }
            return j;
        }

        static string ParseStr(string s, ref int p)
        {
            Ws(s, ref p);
            if (p >= s.Length || s[p] != '"') return "";
            p++;
            var sb = new StringBuilder();
            while (p < s.Length)
            {
                char c = s[p++];
                if (c == '"') break;
                if (c == '\\' && p < s.Length)
                {
                    char e = s[p++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (p + 4 <= s.Length)
                            {
                                int cp = Convert.ToInt32(s.Substring(p, 4), 16);
                                sb.Append((char)cp);
                                p += 4;
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
