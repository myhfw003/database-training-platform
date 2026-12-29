using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dtp.Shared.Completion;

public sealed record ExpectationResult(bool Met, string Detail);

/// <summary>04 §8.3 / 06 §4.1 期望值判定（纯函数）：单值 expect 与多行 rows 两种形态。</summary>
public static class ExpectationEvaluator
{
    public static ExpectationResult Evaluate(JsonElement expect, IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows)
    {
        if (expect.ValueKind != JsonValueKind.Object)
        {
            return new ExpectationResult(false, "expect 声明不是对象");
        }

        if (expect.TryGetProperty("rows", out var rowsExpect) && rowsExpect.ValueKind == JsonValueKind.Object)
        {
            return EvaluateRows(rowsExpect, columns, rows);
        }

        if (!expect.TryGetProperty("operator", out var opEl) || opEl.ValueKind != JsonValueKind.String)
        {
            return new ExpectationResult(false, "expect 缺少 operator");
        }
        var op = opEl.GetString()!;

        if (op is "empty" or "notEmpty")
        {
            var isEmpty = rows.Count == 0;
            var ok = op == "empty" ? isEmpty : !isEmpty;
            return new ExpectationResult(ok, $"{op}: 返回 {rows.Count} 行");
        }

        if (rows.Count == 0)
        {
            return new ExpectationResult(false, "查询返回 0 行");
        }
        if (rows.Count != 1 || columns.Count != 1)
        {
            return new ExpectationResult(false, $"单值断言要求 1 行 1 列，实际 {rows.Count} 行 {columns.Count} 列");
        }

        var value = rows[0].Length > 0 ? rows[0][0] : null;
        var met = Compare(value, op, expect.TryGetProperty("value", out var expected) ? expected : default);
        return new ExpectationResult(met, $"实际值 {Format(value)} 期望 {op} {Format(expected)}");
    }

    private static ExpectationResult EvaluateRows(JsonElement rowsExpect, IReadOnlyList<string> columns, IReadOnlyList<object?[]> rows)
    {
        var mode = rowsExpect.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : "allRows";
        if (!rowsExpect.TryGetProperty("matches", out var matches) || matches.ValueKind != JsonValueKind.Array)
        {
            return new ExpectationResult(false, "rows.matches 缺失");
        }
        var matchList = matches.EnumerateArray().ToList();
        if (matchList.Count != columns.Count)
        {
            return new ExpectationResult(false, $"matches 长度 {matchList.Count} 与结果列数 {columns.Count} 不一致");
        }
        if (rows.Count == 0)
        {
            return new ExpectationResult(false, "查询返回 0 行");
        }

        bool RowMatches(object?[] row)
        {
            for (var i = 0; i < matchList.Count; i++)
            {
                var entry = matchList[i];
                if (entry.ValueKind != JsonValueKind.Object) return false;
                if (!entry.TryGetProperty("operator", out var opEl) || opEl.ValueKind != JsonValueKind.String) return false;
                if (!Compare(row[i], opEl.GetString()!, entry.TryGetProperty("value", out var v) ? v : default)) return false;
            }
            return true;
        }

        if (mode == "containsRow")
        {
            var any = rows.Any(RowMatches);
            return new ExpectationResult(any, $"containsRow: {rows.Count} 行中{(any ? "存在" : "不存在")}匹配行");
        }

        var all = rows.All(RowMatches);
        return new ExpectationResult(all, $"allRows: {rows.Count} 行，{(all ? "全部" : "并非全部")}匹配");
    }

    public static bool Compare(object? actual, string? op, JsonElement expected)
    {
        var expectedIsNull = expected.ValueKind == JsonValueKind.Null || expected.ValueKind == JsonValueKind.Undefined;
        return op switch
        {
            "equals" => !expectedIsNull && IsNullValue(actual) == false && ValuesEqual(actual, expected),
            "notEquals" => expectedIsNull ? !IsNullValue(actual) : IsNullValue(actual) || !ValuesEqual(actual, expected),
            "isNull" => IsNullValue(actual),
            "isNotNull" => !IsNullValue(actual),
            "empty" => IsNullValue(actual) || actual is string s && s.Length == 0,
            "notEmpty" => !IsNullValue(actual) && !(actual is string s2 && s2.Length == 0),
            "gte" => TryNumeric(actual, out var a1) && TryNumericExpected(expected, out var e1) && a1 >= e1,
            "lte" => TryNumeric(actual, out var a2) && TryNumericExpected(expected, out var e2) && a2 <= e2,
            "in" => expected.ValueKind == JsonValueKind.Array
                    && expected.EnumerateArray().Any(item => !IsNullValue(actual) && ValuesEqual(actual, item)),
            "matches" => MatchesRegex(actual, expected),
            _ => false,
        };
    }

    private static bool IsNullValue(object? actual) => actual is null or DBNull;

    private static bool MatchesRegex(object? actual, JsonElement expected)
    {
        if (IsNullValue(actual) || expected.ValueKind != JsonValueKind.String) return false;
        try
        {
            return Regex.IsMatch(ToText(actual), expected.GetString()!, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool ValuesEqual(object? actual, JsonElement expected)
    {
        if (expected.ValueKind == JsonValueKind.Number)
        {
            if (!TryNumeric(actual, out var a)) return false;
            if (!TryNumericExpected(expected, out var e)) return false;
            return a == e;
        }
        if (expected.ValueKind == JsonValueKind.String)
        {
            if (TryNumeric(actual, out var a) && decimal.TryParse(expected.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var e))
            {
                return a == e;
            }
            return string.Equals(ToText(actual), expected.GetString(), StringComparison.Ordinal);
        }
        if (expected.ValueKind == JsonValueKind.True || expected.ValueKind == JsonValueKind.False)
        {
            if (actual is bool b) return b == (expected.ValueKind == JsonValueKind.True);
            return string.Equals(ToText(actual), expected.ValueKind == JsonValueKind.True ? "true" : "false", StringComparison.OrdinalIgnoreCase);
        }
        if (expected.ValueKind == JsonValueKind.Null)
        {
            return IsNullValue(actual);
        }
        return false;
    }

    private static bool TryNumeric(object? actual, out decimal value)
    {
        switch (actual)
        {
            case null or DBNull:
                value = 0;
                return false;
            case decimal d:
                value = d;
                return true;
            case int i:
                value = i;
                return true;
            case long l:
                value = l;
                return true;
            case short s:
                value = s;
                return true;
            case byte b:
                value = b;
                return true;
            case double dbl when !double.IsNaN(dbl) && !double.IsInfinity(dbl):
                value = (decimal)dbl;
                return true;
            case float f when !float.IsNaN(f) && !float.IsInfinity(f):
                value = (decimal)f;
                return true;
            case string str:
                return decimal.TryParse(str, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
            default:
                value = 0;
                return false;
        }
    }

    private static bool TryNumericExpected(JsonElement expected, out decimal value)
    {
        if (expected.ValueKind == JsonValueKind.Number && expected.TryGetDecimal(out value)) return true;
        if (expected.ValueKind == JsonValueKind.String
            && decimal.TryParse(expected.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value)) return true;
        value = 0;
        return false;
    }

    private static string ToText(object? actual) => actual switch
    {
        null => "",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => actual.ToString() ?? "",
    };

    private static string Format(object? value) => value is null ? "NULL" : value is string s ? $"'{s}'" : ToText(value);

    private static string Format(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? "(缺失)" : value.GetRawText();
}
