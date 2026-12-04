using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsConvert.Ir;
using CsConvert.Migration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CsConvert.Analysis
{
    /// <summary>
    /// 内联 SQL 抽取：用 Roslyn 拿真实的字符串字面量（不会被引号配对误伤），
    /// 再筛出 SQL 语句，并顺手把 T-SQL 转成 MySQL。
    /// </summary>
    public class SqlExtractor
    {
        private static readonly Regex IsSql = new Regex(
            @"^\s*(SELECT|INSERT\s+INTO|UPDATE|DELETE\s+FROM|MERGE|EXEC|CALL|WITH)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex TableRef = new Regex(
            @"\b(?:FROM|JOIN|INTO|UPDATE)\s+(?<t>[A-Za-z_\[][\w\.\[\]]*)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public void Extract(ProjectIr ir, List<string> files)
        {
            foreach (string file in files)
            {
                if (file.EndsWith("Designer.cs", System.StringComparison.OrdinalIgnoreCase)) continue;

                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }

                SyntaxTree tree = CSharpSyntaxTree.ParseText(text);

                // 关键：C# 里长 SQL 通常写成 "..." + "..." + "..."，
                // 只取单个字面量会被截断。这里沿 + 的链条把整段拼回来。
                foreach (ExpressionSyntax node in tree.GetRoot().DescendantNodes().OfType<ExpressionSyntax>())
                {
                    var lit = node as LiteralExpressionSyntax;
                    var bin = node as BinaryExpressionSyntax;
                    bool isChain = lit != null && lit.IsKind(SyntaxKind.StringLiteralExpression);
                    bool isAdd = bin != null && bin.IsKind(SyntaxKind.AddExpression);
                    if (!isChain && !isAdd) continue;

                    // 只从链条的最外层开始，避免重复
                    var parentBin = node.Parent as BinaryExpressionSyntax;
                    if (parentBin != null && parentBin.IsKind(SyntaxKind.AddExpression)) continue;

                    string sql = EvalString(node, 0);
                    if (sql == null) continue;
                    sql = sql.Trim();
                    if (sql.Length < 10 || sql.Length > 8000) continue;
                    if (!IsSql.IsMatch(sql)) continue;

                    if (ir.Sqls.Any(s => s.SourceStatement == sql)) continue;

                    SqlConversionResult conv = SqlDialect.ToMySql(sql);

                    var spec = new SqlSpec
                    {
                        Owner = Path.GetFileName(file),
                        SourceStatement = sql,
                        Statement = conv.Sql,
                        Parameters = conv.Parameters,
                        Warnings = conv.Warnings,
                        Converted = true
                    };

                    foreach (Match t in TableRef.Matches(sql))
                    {
                        string table = t.Groups["t"].Value
                            .Replace("[", string.Empty).Replace("]", string.Empty);
                        if (table.StartsWith("dbo.", System.StringComparison.OrdinalIgnoreCase))
                            table = table.Substring(4);
                        if (!spec.Tables.Contains(table)) spec.Tables.Add(table);
                    }

                    ir.Sqls.Add(spec);
                }
            }
        }

        /// <summary>把 "a" + "b" + variable + "c" 里的字面量部分拼起来；遇到非字面量返回 null。</summary>
        private static string EvalString(ExpressionSyntax node, int depth)
        {
            if (depth > 20) return null;

            var literal = node as LiteralExpressionSyntax;
            if (literal != null)
                return literal.IsKind(SyntaxKind.StringLiteralExpression) ? literal.Token.ValueText : null;

            var bin = node as BinaryExpressionSyntax;
            if (bin != null && bin.IsKind(SyntaxKind.AddExpression))
            {
                string left = EvalString(bin.Left, depth + 1);
                if (left == null) return null;
                string right = EvalString(bin.Right, depth + 1);
                if (right == null) return null;
                return left + right;
            }

            return null;
        }
    }
}