using System.Globalization;
using System.Text;

namespace DealFlow.Application.Pricing;

public class FormulaException(string message) : Exception(message);

/// <summary>
/// 設定檔公式的直譯器（試算說明 v1.0 第 4 節）。
/// 支援：數字、"文字"、代碼、+ - * / ( )、== != &lt; &lt;= &gt; &gt;=、
/// if(條件, 成立, 否則)、ceil(x)、round(x)、days_between(a, b)。
/// 自己解析，不呼叫任何動態執行，設定檔塞不進程式碼。
/// </summary>
public static class FormulaEngine
{
    /// <summary>四捨五入到整數（0.5 一律進位）。</summary>
    public static long RoundHalfUp(decimal x) => (long)Math.Round(x, 0, MidpointRounding.AwayFromZero);

    public static object Evaluate(string formula, IReadOnlyDictionary<string, object?> env)
    {
        var p = new Parser(Tokenize(Normalize(formula)), env, formula);
        var v = p.ParseExpression();
        if (!p.AtEnd) throw new FormulaException($"公式寫法有誤：{formula}");
        return v;
    }

    public static decimal EvaluateNumber(string formula, IReadOnlyDictionary<string, object?> env) =>
        ToNumber(Evaluate(formula, env), formula);

    /// <summary>公式裡用到的代碼（不含函數名）。</summary>
    public static List<string> Identifiers(string formula)
    {
        var toks = Tokenize(Normalize(formula));
        var list = new List<string>();
        for (int i = 0; i < toks.Count; i++)
        {
            var t = toks[i];
            if (t.Kind != TokKind.Ident) continue;
            bool isCall = i + 1 < toks.Count && toks[i + 1].Text == "(";
            if (isCall) continue;
            if (!list.Contains(t.Text)) list.Add(t.Text);
        }
        return list;
    }

    static string Normalize(string s) => s.Trim()
        .Replace('（', '(').Replace('）', ')').Replace('，', ',').Replace('＝', '=')
        .Replace('“', '"').Replace('”', '"').Replace('＜', '<').Replace('＞', '>');

    internal static decimal ToNumber(object v, string src) => v switch
    {
        decimal d => d,
        bool b => b ? 1 : 0,
        _ => throw new FormulaException($"「{v}」不是數字（{src}）")
    };

    enum TokKind { Number, String, Ident, Op }
    record Tok(TokKind Kind, string Text);

    static List<Tok> Tokenize(string s)
    {
        var list = new List<Tok>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
            {
                int st = i;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                list.Add(new Tok(TokKind.Number, s[st..i]));
                continue;
            }
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length && s[i] != '"') sb.Append(s[i++]);
                if (i >= s.Length) throw new FormulaException($"文字少了右引號：{s}");
                i++;
                list.Add(new Tok(TokKind.String, sb.ToString()));
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int st = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                list.Add(new Tok(TokKind.Ident, s[st..i]));
                continue;
            }
            string two = i + 1 < s.Length ? s.Substring(i, 2) : "";
            if (two is "==" or "!=" or "<=" or ">=") { list.Add(new Tok(TokKind.Op, two)); i += 2; continue; }
            if ("+-*/(),<>".Contains(c)) { list.Add(new Tok(TokKind.Op, c.ToString())); i++; continue; }
            if (c == '=') { list.Add(new Tok(TokKind.Op, "==")); i++; continue; } // 單一 = 當作比較
            throw new FormulaException($"看不懂的符號「{c}」：{s}");
        }
        return list;
    }

    sealed class Parser(List<Tok> toks, IReadOnlyDictionary<string, object?> env, string src)
    {
        int pos;
        public bool AtEnd => pos >= toks.Count;
        Tok? Peek => pos < toks.Count ? toks[pos] : null;
        bool Accept(string op) { if (Peek is { Kind: TokKind.Op } t && t.Text == op) { pos++; return true; } return false; }
        void Expect(string op) { if (!Accept(op)) throw new FormulaException($"這裡應該是「{op}」：{src}"); }

        public object ParseExpression() => ParseComparison();

        object ParseComparison()
        {
            var left = ParseAdditive();
            while (Peek is { Kind: TokKind.Op } t && t.Text is "==" or "!=" or "<" or "<=" or ">" or ">=")
            {
                pos++;
                var right = ParseAdditive();
                left = Compare(t.Text, left, right) ? 1m : 0m;
            }
            return left;
        }

        bool Compare(string op, object a, object b)
        {
            if (a is string || b is string)
            {
                var eq = string.Equals(a.ToString(), b.ToString(), StringComparison.Ordinal);
                return op switch { "==" => eq, "!=" => !eq, _ => throw new FormulaException($"文字不能比大小：{src}") };
            }
            if (a is DateOnly da && b is DateOnly db)
            {
                int c = da.CompareTo(db);
                return Cmp(op, c);
            }
            var x = ToNumber(a, src); var y = ToNumber(b, src);
            return Cmp(op, x.CompareTo(y));
        }

        static bool Cmp(string op, int c) => op switch
        {
            "==" => c == 0, "!=" => c != 0, "<" => c < 0, "<=" => c <= 0, ">" => c > 0, ">=" => c >= 0, _ => false
        };

        object ParseAdditive()
        {
            var left = ParseTerm();
            while (true)
            {
                if (Accept("+")) left = ToNumber(left, src) + ToNumber(ParseTerm(), src);
                else if (Accept("-")) left = ToNumber(left, src) - ToNumber(ParseTerm(), src);
                else return left;
            }
        }

        object ParseTerm()
        {
            var left = ParseUnary();
            while (true)
            {
                if (Accept("*")) left = ToNumber(left, src) * ToNumber(ParseUnary(), src);
                else if (Accept("/"))
                {
                    var d = ToNumber(ParseUnary(), src);
                    if (d == 0) throw new FormulaException($"除以 0：{src}");
                    left = ToNumber(left, src) / d;
                }
                else return left;
            }
        }

        object ParseUnary()
        {
            if (Accept("-")) return -ToNumber(ParseUnary(), src);
            if (Accept("+")) return ToNumber(ParseUnary(), src);
            return ParsePrimary();
        }

        object ParsePrimary()
        {
            var t = Peek ?? throw new FormulaException($"公式不完整：{src}");
            if (t.Kind == TokKind.Number) { pos++; return decimal.Parse(t.Text, CultureInfo.InvariantCulture); }
            if (t.Kind == TokKind.String) { pos++; return t.Text; }
            if (Accept("(")) { var v = ParseExpression(); Expect(")"); return v; }
            if (t.Kind == TokKind.Ident)
            {
                pos++;
                if (Accept("("))
                {
                    var name = t.Text.ToLowerInvariant();
                    if (name == "if")
                    {
                        var cond = ParseExpression(); Expect(",");
                        // 兩邊都要解析（維持位置），但只回傳其中一個
                        var a = ParseExpression(); Expect(",");
                        var b = ParseExpression(); Expect(")");
                        return Truthy(cond) ? a : b;
                    }
                    var args = new List<object>();
                    if (!Accept(")"))
                    {
                        do args.Add(ParseExpression()); while (Accept(","));
                        Expect(")");
                    }
                    return name switch
                    {
                        "ceil" => Math.Ceiling(Math.Round(ToNumber(args[0], src), 9)),
                        "round" => (decimal)RoundHalfUp(ToNumber(args[0], src)),
                        "days_between" => (decimal)(ToDate(args[1]).DayNumber - ToDate(args[0]).DayNumber),
                        _ => throw new FormulaException($"不支援的函數「{t.Text}」：{src}")
                    };
                }
                if (!env.TryGetValue(t.Text, out var val))
                    throw new FormulaException($"找不到代碼「{t.Text}」：{src}");
                if (val is null) throw new FormulaException($"「{t.Text}」沒有值：{src}");
                return val switch
                {
                    int i => (decimal)i, long l => (decimal)l, double d => (decimal)d, _ => val
                };
            }
            throw new FormulaException($"這裡不能出現「{t.Text}」：{src}");
        }

        bool Truthy(object v) => v switch { string s => s.Length > 0, _ => ToNumber(v, src) != 0 };

        DateOnly ToDate(object v) => v switch
        {
            DateOnly d => d,
            string s when DateOnly.TryParse(s, CultureInfo.InvariantCulture, out var d) => d,
            _ => throw new FormulaException($"「{v}」不是日期：{src}")
        };
    }
}
