using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PeriImporter
{
    /// <summary>Чтение текстового (ASCII) FBX. Дерево получается тем же, что и у бинарного.</summary>
    internal static class FbxAscii
    {
        public static List<FNode> Parse(string path)
        {
            string text = File.ReadAllText(path);
            int p = 0;
            var root = new List<FNode>();
            while (true)
            {
                SkipWs(text, ref p);
                if (p >= text.Length) break;
                var n = ParseNode(text, ref p);
                if (n == null) break;
                root.Add(n);
            }
            return root;
        }

        static void SkipWs(string s, ref int p)
        {
            while (p < s.Length)
            {
                char c = s[p];
                if (char.IsWhiteSpace(c)) { p++; continue; }
                if (c == ';') { while (p < s.Length && s[p] != '\n') p++; continue; }
                break;
            }
        }

        static void SkipInlineWs(string s, ref int p)
        {
            while (p < s.Length && (s[p] == ' ' || s[p] == '\t')) p++;
        }

        /// <summary>Похоже ли на начало нового узла ("Имя:").</summary>
        static bool LooksLikeNode(string s, int p)
        {
            int q = p;
            while (q < s.Length && (char.IsLetterOrDigit(s[q]) || s[q] == '_')) q++;
            if (q == p) return false;
            while (q < s.Length && (s[q] == ' ' || s[q] == '\t')) q++;
            return q < s.Length && s[q] == ':';
        }

        static FNode ParseNode(string s, ref int p)
        {
            SkipWs(s, ref p);
            if (p >= s.Length || s[p] == '}') return null;

            int start = p;
            while (p < s.Length && !char.IsWhiteSpace(s[p]) && s[p] != ':' && s[p] != '{' && s[p] != '}') p++;
            string name = s.Substring(start, p - start);
            if (name.Length == 0) return null;

            var node = new FNode { Name = name };
            var numbers = new List<double>();

            SkipInlineWs(s, ref p);
            if (p < s.Length && s[p] == ':')
            {
                p++;
                while (true)
                {
                    SkipInlineWs(s, ref p);
                    if (p >= s.Length) break;
                    char c = s[p];
                    if (c == '{' || c == '}') break;
                    if (c == ',') { p++; continue; }
                    if (c == '\n' || c == '\r')
                    {
                        // массив может быть разбит на несколько строк: это продолжение,
                        // если следующий токен не "Имя:"
                        int save = p;
                        SkipWs(s, ref p);
                        if (p >= s.Length || s[p] == '}' || LooksLikeNode(s, p)) { p = save; break; }
                        continue;
                    }
                    var v = ParseValue(s, ref p);
                    if (v is double d) { numbers.Add(d); node.P.Add(d); }
                    else node.P.Add(v);
                    SkipInlineWs(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && (s[p] == '\n' || s[p] == '\r')) continue;
                    break;
                }
            }

            SkipInlineWs(s, ref p);
            if (p < s.Length && s[p] == '{')
            {
                p++;
                while (true)
                {
                    SkipWs(s, ref p);
                    if (p >= s.Length) break;
                    if (s[p] == '}') { p++; break; }
                    var child = ParseNode(s, ref p);
                    if (child == null) break;
                    node.C.Add(child);
                }
            }

            // массив вида "a: 1,2,3" сворачиваем в один double[]
            if (name == "a" && numbers.Count > 1)
            {
                node.P.Clear();
                node.P.Add(numbers.ToArray());
            }
            // ...и поднимаем его в родителя (Vertices/PolygonVertexIndex/UV/UVIndex...)
            else if (node.C.Count == 1 && node.C[0].Name == "a" && node.C[0].P.Count == 1 && node.C[0].P[0] is double[] arr)
            {
                node.P.Clear();
                node.P.Add(arr);
                node.C.Clear();
            }

            return node;
        }

        static object ParseValue(string s, ref int p)
        {
            char c = s[p];
            if (c == '"')
            {
                p++;
                var sb = new StringBuilder();
                while (p < s.Length && s[p] != '"')
                {
                    if (s[p] == '\\' && p + 1 < s.Length) { p++; sb.Append(s[p++]); continue; }
                    sb.Append(s[p++]);
                }
                if (p < s.Length) p++;
                return sb.ToString();
            }
            if (c == '*')
            {
                p++;
                int st = p;
                while (p < s.Length && char.IsDigit(s[p])) p++;
                return double.Parse(s.Substring(st, p - st), CultureInfo.InvariantCulture);
            }
            if (char.IsLetter(c) || c == '_')
            {
                int st = p;
                while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_' || s[p] == ':')) p++;
                return s.Substring(st, p - st);
            }
            // число
            int start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '-' || s[p] == '+' || s[p] == '.' || s[p] == 'e' || s[p] == 'E'))
                p++;
            if (p > start &&
                double.TryParse(s.Substring(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                return d;
            if (p < s.Length) p++;
            return 0.0;
        }
    }
}
