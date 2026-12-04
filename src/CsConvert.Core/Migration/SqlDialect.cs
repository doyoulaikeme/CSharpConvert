using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CsConvert.Migration
{
    public class SqlConversionResult
    {
        public string Sql { get; set; }
        public List<string> Parameters { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public bool Clean { get { return Warnings.Count == 0; } }
    }

    /// <summary>
    /// T-SQL（SQL Server）→ MySQL 8 的方言转换。
    /// 做法：先把字符串字面量和注释"打码"成占位符，只在代码区做替换，
    /// 最后还原。这样 @变量、[标识符] 的替换不会误伤 'a@b.com' 这类常量。
    /// 能确定映射的直接换；映射有歧义的保留原样并记一条 warning，交给人工确认。
    /// </summary>
    public static class SqlDialect
    {
        private const char MarkOpen = '\u0001';
        private const char MarkClose = '\u0002';

        private static readonly Dictionary<string, string> DatePartFunc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "yy", "YEAR" }, { "yyyy", "YEAR" }, { "year", "YEAR" },
            { "qq", "QUARTER" }, { "q", "QUARTER" }, { "quarter", "QUARTER" },
            { "mm", "MONTH" }, { "m", "MONTH" }, { "month", "MONTH" },
            { "dd", "DAY" }, { "d", "DAY" }, { "day", "DAY" },
            { "hh", "HOUR" }, { "hour", "HOUR" },
            { "mi", "MINUTE" }, { "n", "MINUTE" }, { "minute", "MINUTE" },
            { "ss", "SECOND" }, { "s", "SECOND" }, { "second", "SECOND" },
            { "wk", "WEEK" }, { "ww", "WEEK" }, { "week", "WEEK" }
        };

        private static readonly Dictionary<string, string> AddUnit = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "yy", "YEAR" }, { "yyyy", "YEAR" }, { "year", "YEAR" },
            { "qq", "QUARTER" }, { "q", "QUARTER" }, { "quarter", "QUARTER" },
            { "mm", "MONTH" }, { "m", "MONTH" }, { "month", "MONTH" },
            { "dd", "DAY" }, { "d", "DAY" }, { "day", "DAY" },
            { "hh", "HOUR" }, { "hour", "HOUR" },
            { "mi", "MINUTE" }, { "n", "MINUTE" }, { "minute", "MINUTE" },
            { "ss", "SECOND" }, { "s", "SECOND" }, { "second", "SECOND" },
            { "wk", "WEEK" }, { "ww", "WEEK" }, { "week", "WEEK" },
            { "ms", "MICROSECOND" }, { "millisecond", "MICROSECOND" }
        };

        public static SqlConversionResult ToMySql(string tsql)
        {
            var result = new SqlConversionResult();
            if (string.IsNullOrWhiteSpace(tsql))
            {
                result.Sql = tsql ?? string.Empty;
                return result;
            }

            string source = tsql.Trim();
            var literals = new List<string>();
            string work = Mask(source, literals);

            // --- 需要人工确认的构造：先记 warning，能降级的再降级 ---
            WarnIf(result, source, @"\bEXEC(UTE)?\b", "存储过程调用：MySQL 需改为 CALL / CallableStatement，参数与结果集要重写");
            WarnIf(result, source, @"\bMERGE\b", "MERGE：MySQL 需拆成 INSERT ... ON DUPLICATE KEY UPDATE 或先查后写");
            WarnIf(result, source, @"\b(PIVOT|UNPIVOT)\b", "PIVOT/UNPIVOT：MySQL 无对应语法，需改为条件聚合");
            WarnIf(result, source, @"\bOUTPUT\s+INSERTED", "OUTPUT INSERTED：MySQL 用 LAST_INSERT_ID() 或再查一次");
            WarnIf(result, source, @"(?<!\w)#\w+", "临时表 #tmp：MySQL 用 CREATE TEMPORARY TABLE");
            WarnIf(result, source, @"@@ROWCOUNT", "@@ROWCOUNT：MySQL 用 ROW_COUNT()");
            WarnIf(result, source, @"\bTRY_CAST\b|\bTRY_CONVERT\b", "TRY_CAST/TRY_CONVERT：MySQL 无等价物，需在应用层兜住转换异常");
            WarnIf(result, source, @"\bFORMAT\s*\(", "FORMAT()：改用 DATE_FORMAT() 并确认格式串");
            WarnIf(result, source, @"\bDATENAME\s*\(", "DATENAME()：改用 DATE_FORMAT() 取名称");
            WarnIf(result, source, @"'[^']*'\s*\+|\+\s*'[^']*'", "字符串 + 拼接：MySQL 默认把 + 当加法，需改为 CONCAT()");
            WarnIf(result, source, @"\bFOR\s+XML\b", "FOR XML：MySQL 无此能力，需在应用层序列化");

            // --- 静态替换 ---
            work = Regex.Replace(work, @"\bGETDATE\s*\(\s*\)", "NOW()", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bGETUTCDATE\s*\(\s*\)", "UTC_TIMESTAMP()", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bSYS(DATE|)DATETIME\s*\(\s*\)", "NOW(6)", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bSYSDATETIMEOFFSET\s*\(\s*\)", "NOW(6)", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bSCOPE_IDENTITY\s*\(\s*\)", "LAST_INSERT_ID()", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"@@IDENTITY", "LAST_INSERT_ID()", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bNEWID\s*\(\s*\)", "UUID()", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bISNULL\s*\(", "IFNULL(", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bLEN\s*\(", "CHAR_LENGTH(", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bDATALENGTH\s*\(", "LENGTH(", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bIIF\s*\(", "IF(", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bWITH\s*\(\s*NOLOCK\s*\)", string.Empty, RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bSET\s+NOCOUNT\s+ON\s*;?", string.Empty, RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"^\s*GO\s*$", string.Empty, RegexOptions.IgnoreCase | RegexOptions.Multiline);

            // CHARINDEX(a, b) → LOCATE(a, b)
            // 函数改写统一走“配对括号解析”，否则 CONVERT(varchar(10), NOW(), 120) 这种嵌套会被正则切错
            work = RewriteFunction(work, "CHARINDEX", args =>
            {
                if (args.Count < 2) return null;
                return "LOCATE(" + args[0] + ", " + args[1] + ")";
            });

            work = RewriteFunction(work, "DATEADD", args =>
            {
                if (args.Count < 3) return null;
                string unit = MapUnit(args[0]);
                if (unit == null)
                {
                    result.Warnings.Add("DATEADD(" + args[0] + ", ...) 的单位无映射，需人工改写");
                    return null;
                }
                string n = args[1].Trim();
                if (!Regex.IsMatch(n, @"^-?\d+$"))
                    result.Warnings.Add("DATEADD 的增量不是字面量（" + n + "）：MySQL 的 INTERVAL 只接受常量，需改写计算式");
                return "DATE_ADD(" + args[2] + ", INTERVAL " + n + " " + unit + ")";
            });

            work = RewriteFunction(work, "DATEDIFF", args =>
            {
                if (args.Count < 3) return null;
                string unit = args[0].Trim();
                if (unit.Equals("day", StringComparison.OrdinalIgnoreCase) || unit.Equals("dd", StringComparison.OrdinalIgnoreCase)
                    || unit.Equals("d", StringComparison.OrdinalIgnoreCase))
                    return "DATEDIFF(" + args[2] + ", " + args[1] + ")";

                string mapped = MapUnit(unit);
                if (mapped == null) return null;
                result.Warnings.Add("DATEDIFF 按 " + unit + " 计数：已改为 TIMESTAMPDIFF，注意 T-SQL 是“跨边界计数”、MySQL 是“整差值”");
                return "TIMESTAMPDIFF(" + mapped + ", " + args[1] + ", " + args[2] + ")";
            });

            work = RewriteFunction(work, "DATEPART", args =>
            {
                if (args.Count < 2) return null;
                string func;
                if (!DatePartFunc.TryGetValue(args[0].Trim(), out func))
                {
                    result.Warnings.Add("DATEPART(" + args[0] + ", ...) 无直接映射，需人工改写");
                    return null;
                }
                return func + "(" + args[1] + ")";
            });

            work = RewriteFunction(work, "CONVERT", args =>
            {
                if (args.Count < 2) return null;
                string type = args[0].Trim().ToLowerInvariant();
                string expr = args[1];
                string style = args.Count > 2 ? args[2].Trim() : null;
                int declaredLength = 0;
                Match len = Regex.Match(type, @"\(\s*(?<n>\d+)\s*\)");
                if (len.Success) declaredLength = int.Parse(len.Groups["n"].Value);

                if (type.StartsWith("varchar") || type.StartsWith("nvarchar") || type.StartsWith("char"))
                {
                    if (style != null)
                    {
                        string fmt = StyleFormat(style, declaredLength);
                        if (fmt != null) return "DATE_FORMAT(" + expr + ", '" + fmt + "')";
                        result.Warnings.Add("CONVERT(..., style " + style + ") 的格式串无映射，已降级为 CAST AS CHAR");
                    }
                    return "CAST(" + expr + " AS CHAR)";
                }
                if (type.StartsWith("int") || type.StartsWith("bigint") || type.StartsWith("smallint") || type.StartsWith("tinyint") || type == "bit")
                    return "CAST(" + expr + " AS SIGNED)";
                if (type.StartsWith("decimal") || type.StartsWith("numeric") || type.StartsWith("money"))
                    return "CAST(" + expr + " AS DECIMAL" + (len.Success ? len.Value : "(18,2)") + ")";
                if (type.StartsWith("datetime") || type.StartsWith("smalldatetime"))
                    return "CAST(" + expr + " AS DATETIME)";
                if (type.StartsWith("date"))
                    return "CAST(" + expr + " AS DATE)";
                if (type.StartsWith("float") || type.StartsWith("real"))
                    return "CAST(" + expr + " AS DOUBLE)";
                return null;
            });

            // CAST(x AS nvarchar) → CAST(x AS CHAR)
            work = Regex.Replace(work, @"\bAS\s+(n?varchar|nchar)\s*(\(\s*\d+\s*\))?", "AS CHAR", RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\bAS\s+(int|bigint|bit)\b", "AS SIGNED", RegexOptions.IgnoreCase);

            // TOP n → LIMIT n
            string limit = null;
            work = Regex.Replace(work,
                @"(?<sel>\bSELECT\s+(?:DISTINCT\s+|ALL\s+)?)TOP\s+(?:\(\s*)?(?<n>\d+|@\w+)(?:\s*\))?(?:\s+PERCENT)?\s+",
                m =>
                {
                    limit = m.Groups["n"].Value;
                    return m.Groups["sel"].Value;
                }, RegexOptions.IgnoreCase);

            // OFFSET n ROWS FETCH NEXT m ROWS ONLY → LIMIT m OFFSET n
            work = Regex.Replace(work,
                @"\bOFFSET\s+(?<o>\d+)\s+ROWS?\s+FETCH\s+NEXT\s+(?<m>\d+)\s+ROWS?\s+ONLY",
                "LIMIT ${m} OFFSET ${o}", RegexOptions.IgnoreCase);

            // [dbo].[Table] / [Table] → `table`
            work = Regex.Replace(work, @"\[\s*dbo\s*\]\s*\.\s*", string.Empty, RegexOptions.IgnoreCase);
            work = Regex.Replace(work, @"\[(?<id>[^\]]+)\]", "`${id}`");

            // @param → #{param}（MyBatis 占位）
            work = Regex.Replace(work, @"(?<!@)@(?<p>\w+)", m =>
            {
                string p = m.Groups["p"].Value;
                if (!result.Parameters.Contains(p)) result.Parameters.Add(p);
                return "#{" + p + "}";
            });

            // 收尾：去掉行尾空白、压缩空行
            var lines = work.Replace("\r\n", "\n").Split('\n');
            var cleaned = new List<string>();
            foreach (string line in lines)
            {
                string t = line.TrimEnd();
                if (t.Length == 0 && (cleaned.Count == 0 || cleaned[cleaned.Count - 1].Length == 0)) continue;
                cleaned.Add(t);
            }
            work = string.Join("\n", cleaned).Trim().TrimEnd(';');

            if (limit != null && !Regex.IsMatch(work, @"\bLIMIT\b", RegexOptions.IgnoreCase))
                work += " LIMIT " + (limit.StartsWith("@") ? "#{" + limit.Substring(1) + "}" : limit);

            result.Sql = Unmask(work, literals).Trim();
            return result;
        }

        /// <summary>按"配对括号"替换函数调用，rewrite 返回 null 表示保持原样。</summary>
        private static string RewriteFunction(string sql, string name, Func<List<string>, string> rewrite)
        {
            int cursor = 0;
            var sb = new StringBuilder(sql.Length);

            while (cursor < sql.Length)
            {
                int start = IndexOfCall(sql, name, cursor);
                if (start < 0)
                {
                    sb.Append(sql, cursor, sql.Length - cursor);
                    break;
                }

                int open = start + name.Length;
                while (open < sql.Length && char.IsWhiteSpace(sql[open])) open++;
                if (open >= sql.Length || sql[open] != '(')
                {
                    sb.Append(sql, cursor, open - cursor);
                    cursor = open;
                    continue;
                }

                int depth = 0, end = -1;
                for (int i = open; i < sql.Length; i++)
                {
                    if (sql[i] == '(') depth++;
                    else if (sql[i] == ')')
                    {
                        depth--;
                        if (depth == 0) { end = i; break; }
                    }
                }
                if (end < 0)
                {
                    sb.Append(sql, cursor, sql.Length - cursor);
                    break;
                }

                List<string> args = SplitArgs(sql.Substring(open + 1, end - open - 1));
                string replaced = rewrite(args);

                sb.Append(sql, cursor, start - cursor);
                sb.Append(replaced ?? sql.Substring(start, end - start + 1));
                cursor = end + 1;
            }

            return sb.ToString();
        }

        private static int IndexOfCall(string sql, string name, int from)
        {
            int i = from;
            while (i < sql.Length)
            {
                i = sql.IndexOf(name, i, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return -1;

                bool leftOk = i == 0 || !(char.IsLetterOrDigit(sql[i - 1]) || sql[i - 1] == '_' || sql[i - 1] == '@');
                int j = i + name.Length;
                while (j < sql.Length && char.IsWhiteSpace(sql[j])) j++;
                bool rightOk = j < sql.Length && sql[j] == '(';

                if (leftOk && rightOk) return i;
                i += name.Length;
            }
            return -1;
        }

        private static List<string> SplitArgs(string inner)
        {
            var list = new List<string>();
            int depth = 0, start = 0;
            for (int i = 0; i < inner.Length; i++)
            {
                char c = inner[i];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0)
                {
                    list.Add(inner.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            string last = inner.Substring(start).Trim();
            if (last.Length > 0 || list.Count > 0) list.Add(last);
            return list;
        }

        /// <summary>SQL Server 的 CONVERT style → MySQL 的 DATE_FORMAT 格式串。</summary>
        private static string StyleFormat(string style, int declaredLength)
        {
            switch (style)
            {
                case "120": return declaredLength > 0 && declaredLength <= 10 ? "%Y-%m-%d" : "%Y-%m-%d %H:%i:%s";
                case "121": return "%Y-%m-%d %H:%i:%s";
                case "126": return "%Y-%m-%dT%H:%i:%s";
                case "23": return "%Y-%m-%d";
                case "112": return "%Y%m%d";
                case "102": return "%Y.%m.%d";
                case "111": return "%Y/%m/%d";
                case "101": return "%m/%d/%Y";
                case "108": return "%H:%i:%s";
                default: return null;
            }
        }

        private static void WarnIf(SqlConversionResult result, string sql, string pattern, string message)
        {
            if (Regex.IsMatch(sql, pattern, RegexOptions.IgnoreCase) && !result.Warnings.Contains(message))
                result.Warnings.Add(message);
        }

        private static string MapUnit(string unit)
        {
            string m;
            return AddUnit.TryGetValue(unit.Trim(), out m) ? m : null;
        }

        /// <summary>把 '...' 字面量与 -- / 块注释替换成占位符，避免后续替换误伤。</summary>
        private static string Mask(string sql, List<string> literals)
        {
            var sb = new StringBuilder(sql.Length);
            int i = 0;
            while (i < sql.Length)
            {
                char c = sql[i];

                // N'...' / n'...' → 直接按普通字面量处理，去掉前缀
                if ((c == 'N' || c == 'n') && i + 1 < sql.Length && sql[i + 1] == '\''
                    && (i == 0 || !char.IsLetterOrDigit(sql[i - 1])))
                {
                    i++;
                    c = sql[i];
                }

                if (c == '\'')
                {
                    int start = i;
                    i++;
                    while (i < sql.Length)
                    {
                        if (sql[i] == '\'')
                        {
                            if (i + 1 < sql.Length && sql[i + 1] == '\'') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    string literal = sql.Substring(start, Math.Min(i, sql.Length) - start);
                    sb.Append(MarkOpen).Append(literals.Count).Append(MarkClose);
                    literals.Add(literal);
                    continue;
                }

                if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    while (i < sql.Length && sql[i] != '\n') i++;
                    continue;
                }

                if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, sql.Length);
                    sb.Append('\n');
                    continue;
                }

                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static string Unmask(string sql, List<string> literals)
        {
            return Regex.Replace(sql, MarkOpen + @"(\d+)" + MarkClose, m =>
            {
                int idx = int.Parse(m.Groups[1].Value);
                return idx < literals.Count ? literals[idx] : m.Value;
            });
        }
    }
}