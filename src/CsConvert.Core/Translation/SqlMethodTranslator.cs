using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CsConvert.Migration;

namespace CsConvert.Translation
{
    public class SqlMethodResult
    {
        public string Code { get; set; }
        public bool Confident { get; set; }
        public List<string> Issues { get; set; } = new List<string>();
    }

    /// <summary>
    /// 规则化"数据库方法"：把 using(SqlConnection) + SqlCommand + AddWithValue +
    /// ExecuteNonQuery/ExecuteScalar/ExecuteReader 这一套，直接翻成 JdbcTemplate 调用。
    /// 这是老 HIS 里最常见、也最费人的一类方法；形状不对就整段交回模型，不做半吊子改写。
    /// </summary>
    public static class SqlMethodTranslator
    {
        private static readonly Regex SqlLiteral = new Regex(
            @"(?:string|var)\s+\w+\s*=\s*(?<lit>""[^""]*""(?:\s*\+\s*""[^""]*"")*)",
            RegexOptions.Compiled);

        private static readonly Regex SqlInline = new Regex(
            @"new\s+SqlCommand\s*\(\s*(?<lit>""[^""]*""(?:\s*\+\s*""[^""]*"")*)",
            RegexOptions.Compiled);

        private static readonly Regex ParamAdd = new Regex(
            @"AddWithValue\s*\(\s*""@(?<n>\w+)""\s*,\s*(?<v>[^()]*(?:\([^()]*\))?[^()]*)\)",
            RegexOptions.Compiled);

        private static readonly Regex ObjectInit = new Regex(
            @"new\s+(?<cls>\w+)\s*\{(?<body>[^{}]*)\}",
            RegexOptions.Compiled);

        private static readonly Regex ReaderRef = new Regex(
            @"reader\s*\[\s*""(?<c>[^""]+)""\s*\]",
            RegexOptions.Compiled);

        /// <summary>
        /// body：C# 方法体原文；javaReturnType：已生成的 Java 返回类型（如 Account / List&lt;Account&gt; / Integer）；
        /// models：已生成模型类 → 字段表（字段名 → Java 类型），用于生成 setter 映射。
        /// </summary>
        public static SqlMethodResult Convert(string body, string javaReturnType,
            IDictionary<string, IDictionary<string, string>> models)
        {
            var result = new SqlMethodResult { Confident = false };
            if (string.IsNullOrWhiteSpace(body)) return result;

            string code = StripComments(body);

            if (code.IndexOf("new SqlConnection(", StringComparison.Ordinal) < 0
                || code.IndexOf("SqlCommand(", StringComparison.Ordinal) < 0)
            {
                result.Issues.Add("不是 SqlConnection/SqlCommand 方法");
                return result;
            }

            Match lit = SqlLiteral.Match(code);
            if (!lit.Success) lit = SqlInline.Match(code);
            if (!lit.Success)
            {
                result.Issues.Add("找不到 SQL 字面量");
                return result;
            }

            string rawSql = string.Concat(
                Regex.Matches(lit.Groups["lit"].Value, @"""(?<s>[^""]*)""").Cast<Match>()
                     .Select(m => m.Groups["s"].Value));

            var prms = ParamAdd.Matches(code).Cast<Match>()
                .Select(m => new { Name = m.Groups["n"].Value, Value = ConvertExpr(m.Groups["v"].Value.Trim()) })
                .ToList();

            string returnType = (javaReturnType ?? "void").Trim();
            string args = prms.Count == 0 ? string.Empty
                : ", " + string.Join(", ", prms.Select(p => p.Value));

            // --- 非查询 ---
            if (code.IndexOf("ExecuteNonQuery()", StringComparison.Ordinal) >= 0)
            {
                result.Code = "jdbcTemplate.update(" + MySql(rawSql) + args + ");";
                result.Confident = true;
                return result;
            }

            // --- 标量 ---
            if (code.IndexOf("ExecuteScalar()", StringComparison.Ordinal) >= 0)
            {
                string boxed = ScalarClass(returnType);
                if (boxed == null)
                {
                    result.Issues.Add("ExecuteScalar 的返回类型不认识：" + returnType);
                    return result;
                }

                var sb = new StringBuilder();
                sb.AppendLine(boxed + " value = jdbcTemplate.queryForObject(" + MySql(rawSql) + ", "
                              + boxed + ".class" + args + ");");
                if (returnType == "Integer" || returnType == "int")
                    sb.Append("return value == null ? 0 : value;");
                else if (returnType == "Long" || returnType == "long")
                    sb.Append("return value == null ? 0L : value;");
                else
                    sb.Append("return value;");

                result.Code = sb.ToString();
                result.Confident = true;
                return result;
            }

            // --- 结果集 ---
            if (code.IndexOf("ExecuteReader()", StringComparison.Ordinal) < 0)
            {
                result.Issues.Add("没有找到 ExecuteNonQuery/ExecuteScalar/ExecuteReader");
                return result;
            }

            bool isList = returnType.StartsWith("List<", StringComparison.Ordinal);
            string bean = isList
                ? returnType.Substring(5, returnType.Length - 6).Trim()
                : returnType;

            IDictionary<string, string> fields;
            if (!models.TryGetValue(bean, out fields))
            {
                result.Issues.Add("结果集要映射到 " + bean + "，但这个模型类没有生成");
                return result;
            }

            Match init = ObjectInit.Match(code);
            if (!init.Success)
            {
                result.Issues.Add("结果集里没找到 new " + bean + " { ... } 映射");
                return result;
            }

            var sets = new List<string>();
            foreach (string assignment in SplitTopLevel(init.Groups["body"].Value, ','))
            {
                string a = assignment.Trim();
                if (a.Length == 0) continue;

                int eq = a.IndexOf('=');
                if (eq <= 0)
                {
                    result.Issues.Add("映射语句看不懂：" + a);
                    return result;
                }

                string prop = a.Substring(0, eq).Trim();
                string expr = a.Substring(eq + 1).Trim();

                string field = char.ToLowerInvariant(prop[0]) + prop.Substring(1);
                string javaType;
                if (!fields.TryGetValue(field, out javaType)) javaType = "Object";

                string conv;
                if (!ReaderToJava(expr, javaType, out conv))
                {
                    result.Issues.Add("列表达式无法转换：" + expr);
                    return result;
                }

                sets.Add("bean.set" + char.ToUpperInvariant(prop[0]) + prop.Substring(1) + "(" + conv + ");");
            }

            if (sets.Count == 0)
            {
                result.Issues.Add("结果集没有任何字段映射");
                return result;
            }

            var outSb = new StringBuilder();
            outSb.AppendLine("List<Map<String, Object>> rows = jdbcTemplate.queryForList(" + MySql(rawSql) + args + ");");

            if (isList)
            {
                outSb.AppendLine("List<" + bean + "> list = new java.util.ArrayList<>();");
                outSb.AppendLine("for (Map<String, Object> row : rows) {");
                outSb.AppendLine("    " + bean + " bean = new " + bean + "();");
                foreach (string s in sets) outSb.AppendLine("    " + s);
                outSb.AppendLine("    list.add(bean);");
                outSb.AppendLine("}");
                outSb.Append("return list;");
            }
            else
            {
                outSb.AppendLine("if (rows.isEmpty()) return null;");
                outSb.AppendLine("Map<String, Object> row = rows.get(0);");
                outSb.AppendLine(bean + " bean = new " + bean + "();");
                foreach (string s in sets) outSb.AppendLine(s);
                outSb.Append("return bean;");
            }

            result.Code = outSb.ToString();
            result.Confident = true;
            return result;
        }

        /// <summary>reader["col"] / Convert.ToInt32(reader["col"]) / .ToString() 统一转成 row.get + 强转。</summary>
        private static bool ReaderToJava(string expr, string javaType, out string java)
        {
            java = null;
            Match m = ReaderRef.Match(expr);
            if (!m.Success) return false;

            string col = m.Groups["c"].Value;
            string get = "row.get(\"" + col + "\")";

            string e = expr.Trim();
            if (e.StartsWith("Convert.ToInt32(", StringComparison.Ordinal))
                java = "((Number) " + get + ").intValue()";
            else if (e.StartsWith("Convert.ToInt64(", StringComparison.Ordinal))
                java = "((Number) " + get + ").longValue()";
            else if (e.StartsWith("Convert.ToDouble(", StringComparison.Ordinal))
                java = "((Number) " + get + ").doubleValue()";
            else if (e.StartsWith("Convert.ToDecimal(", StringComparison.Ordinal))
                java = "new java.math.BigDecimal(String.valueOf(" + get + "))";
            else if (e.StartsWith("Convert.ToBoolean(", StringComparison.Ordinal))
                java = "((Number) " + get + ").intValue() != 0";
            else if (e.StartsWith("Convert.ToDateTime(", StringComparison.Ordinal))
                java = "((java.sql.Timestamp) " + get + ").toLocalDateTime()";
            else if (e.EndsWith(".ToString()", StringComparison.Ordinal))
                java = "String.valueOf(" + get + ")";
            else if (e == m.Value)
                java = javaType == "String" ? "String.valueOf(" + get + ")" : get;
            else
                return false;

            return true;
        }

        private static string ScalarClass(string returnType)
        {
            switch (returnType)
            {
                case "Integer":
                case "int": return "Integer";
                case "Long":
                case "long": return "Long";
                case "Double":
                case "double": return "Double";
                case "BigDecimal": return "java.math.BigDecimal";
                case "Boolean":
                case "boolean": return "Boolean";
                case "String": return "String";
                default: return null;
            }
        }

        /// <summary>T-SQL 方言转换 + 参数占位符还原成 JDBC 的 ?（顺序与 AddWithValue 一致）。</summary>
        private static string MySql(string sql)
        {
            SqlConversionResult conv = SqlDialect.ToMySql(sql);
            string s = conv.Sql ?? sql;
            s = Regex.Replace(s, @"#\{\w+\}", "?");
            s = Regex.Replace(s, @"@\w+", "?");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string ConvertExpr(string expr)
        {
            string e = expr;
            e = e.Replace("Convert.ToInt32(", "Integer.parseInt(")
                 .Replace("Convert.ToInt64(", "Long.parseLong(")
                 .Replace("Convert.ToDecimal(", "new java.math.BigDecimal(")
                 .Replace("Convert.ToDouble(", "Double.parseDouble(")
                 .Replace("Convert.ToString(", "String.valueOf(");
            return e;
        }

        private static IEnumerable<string> SplitTopLevel(string text, char sep)
        {
            int depth = 0;
            var start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == sep && depth == 0)
                {
                    yield return text.Substring(start, i - start);
                    start = i + 1;
                }
            }
            if (start < text.Length) yield return text.Substring(start);
        }

        private static string StripComments(string code)
        {
            code = Regex.Replace(code, @"/\*[\s\S]*?\*/", string.Empty);
            code = Regex.Replace(code, @"(?m)^\s*//.*$", string.Empty);
            return code;
        }
    }
}