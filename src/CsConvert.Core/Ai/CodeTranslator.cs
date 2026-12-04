using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CsConvert.Translation;

namespace CsConvert.Ai
{
    public class TranslateReport
    {
        public int Total { get; set; }
        public int Translated { get; set; }      // 模型翻译
        public int RuleTranslated { get; set; }  // 规则转译（没花 token）
        public int UiMoved { get; set; }         // 事件处理器，逻辑已在前端
        public int SqlTranslated { get; set; }   // 数据库方法，规则直出 JdbcTemplate
        public int Skipped { get; set; }         // 之前已经翻过
        public int Failed { get; set; }
        public List<string> Details { get; set; } = new List<string>();
    }

    /// <summary>
    /// 扫描生成目录里的 @AI-BEGIN / @AI-END 标记，逐个方法回填。
    /// 顺序：先试规则转译（不花钱、秒出），规则判定"拿不准"才请求模型。
    /// 标记式回填的好处：模板生成和翻译互不干扰，重跑幂等——已翻过的直接跳过。
    /// </summary>
    public class CodeTranslator
    {
        /// <summary>进度回调：CLI 写控制台，GUI 写日志框。</summary>
        public Action<string> Log { get; set; } = Console.WriteLine;

        /// <summary>true 时连已经翻过的方法也重翻一遍。</summary>
        public bool Force { get; set; }

        private static readonly Regex Block = new Regex(
            @"// @AI-BEGIN (?<name>\w+)(?<body>.*?)// @AI-END \k<name>",
            RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex ParamType = new Regex(@"\(\s*(?<type>\w+)\s+(?<var>\w+)\s*\)", RegexOptions.Compiled);
        private static readonly Regex DtoField = new Regex(@"private\s+(?<type>[\w\.<>]+)\s+(?<name>\w+)\s*;", RegexOptions.Compiled);

        public async Task<TranslateReport> RunAsync(string outDir, AiSettings settings, string stackName,
            string only, CancellationToken ct)
        {
            var report = new TranslateReport();
            string javaRoot = Path.Combine(outDir, "src", "main", "java");
            if (!Directory.Exists(javaRoot))
                throw new DirectoryNotFoundException("找不到生成目录：" + javaRoot + "，先执行 csconvert gen");

            var files = Directory.GetFiles(javaRoot, "*.java", SearchOption.AllDirectories)
                .Where(f => !string.IsNullOrWhiteSpace(only)
                    ? f.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0
                    : true)
                .ToList();

            var models = LoadModels(javaRoot);

            using (var client = new AiClient(settings))
            {
                foreach (string file in files)
                {
                    string text = File.ReadAllText(file);
                    MatchCollection matches = Block.Matches(text);
                    if (matches.Count == 0) continue;

                    // 只有业务类里注入了 JdbcTemplate，SQL 转译的产物才能编译
                    bool canUseJdbc = text.IndexOf("JdbcTemplate jdbcTemplate", StringComparison.Ordinal) >= 0;

                    var rebuilt = new StringBuilder(text.Length);
                    int cursor = 0;

                    foreach (Match m in matches)
                    {
                        report.Total++;
                        string name = m.Groups["name"].Value;
                        string original = m.Groups["body"].Value;
                        // 标记块里的 C# 原文是以 // 注释形式塞进来的，先还原成真代码再交给规则/模型
                        string csBody = ExtractCSharp(original);
                        string signature = FindSignature(text, m.Index);
                        DtoInfo dto = DescribeFields(javaRoot, signature);

                        rebuilt.Append(text, cursor, m.Index - cursor);

                        if (!Force && IsAlreadyTranslated(original))
                        {
                            report.Skipped++;
                            rebuilt.Append(m.Value);
                            cursor = m.Index + m.Length;
                            continue;
                        }

                        string translated = null;
                        string origin = null;

                        // ① 页面事件处理器：逻辑本来就该在前端，服务端只留个说明桩，别让它编译炸
                        if (LooksLikeUiHandler(csBody))
                        {
                            translated = BuildUiStub(signature, csBody);
                            origin = "前端迁移";
                            report.UiMoved++;
                            report.Details.Add("UI   " + Path.GetFileName(file) + " :: " + name);
                            Log("  事件已在前端 " + Path.GetFileName(file) + " :: " + name);
                        }
                        else
                        {
                            // ② 数据库方法：SqlConnection + SqlCommand 这一套形状固定，直接出 JdbcTemplate
                            SqlMethodResult sqlRule = canUseJdbc
                                ? SqlMethodTranslator.Convert(csBody, JavaReturnOf(signature), models)
                                : new SqlMethodResult();
                            if (sqlRule.Confident)
                            {
                                translated = sqlRule.Code;
                                origin = "SQL ";
                                report.SqlTranslated++;
                                report.Details.Add("SQL  " + Path.GetFileName(file) + " :: " + name);
                                Log("  SQL 转译 " + Path.GetFileName(file) + " :: " + name);
                            }

                            // ③ 规则转译：能确定语义的写法直接出 Java，不占 token
                            TranspileResult rule = sqlRule.Confident
                                ? new TranspileResult { Confident = false }
                                : CSharpToJava.Convert(csBody, dto.ParamName, dto.Getters, dto.ParamTypes);
                            if (translated == null && rule.Confident)
                            {
                                translated = rule.Code;
                                origin = "规则";
                                report.RuleTranslated++;
                                report.Details.Add("RULE " + Path.GetFileName(file) + " :: " + name);
                                Log("  规则转译 " + Path.GetFileName(file) + " :: " + name);
                            }
                            else if (translated == null)
                            {
                                // ④ 前面都没拿下 → 模型；把规则给出的原因一起带上，提示词更聚焦
                                try
                                {
                                    Log("  模型翻译 " + Path.GetFileName(file) + " :: " + name
                                        + (rule.Issues.Count > 0 ? "（" + rule.Issues[0] + "）" : string.Empty));
                                    translated = await client.ChatAsync(
                                        PromptTemplates.Build(signature, csBody, stackName, dto.Describe, rule.Issues),
                                        ct).ConfigureAwait(false);
                                    translated = Cleanup(translated);

                                    if (string.IsNullOrWhiteSpace(translated))
                                        throw new AiException("模型返回空内容");

                                    origin = "AI";
                                    report.Translated++;
                                    report.Details.Add("OK   " + Path.GetFileName(file) + " :: " + name);
                                }
                                catch (Exception ex)
                                {
                                    report.Failed++;
                                    report.Details.Add("FAIL " + Path.GetFileName(file) + " :: " + name + " -> " + ex.Message);
                                    translated = null;
                                }
                            }
                        }

                        if (translated == null)
                        {
                            rebuilt.Append(m.Value);
                        }
                        else
                        {
                            rebuilt.Append("// @AI-BEGIN ").Append(name).AppendLine();
                            rebuilt.Append("        // 由").Append(origin).Append("翻译，原文见 C# 源文件");
                            rebuilt.AppendLine();
                            foreach (string line in translated.Split('\n'))
                                rebuilt.AppendLine("        " + line.TrimEnd());
                            rebuilt.Append("        // @AI-END ").Append(name);
                        }

                        cursor = m.Index + m.Length;
                    }

                    rebuilt.Append(text, cursor, text.Length - cursor);
                    File.WriteAllText(file, rebuilt.ToString(), new UTF8Encoding(false));
                }
            }

            return report;
        }

        /// <summary>从生成的 Java 签名里取返回类型，SQL 转译要靠它决定 queryForList / queryForObject。</summary>
        private static string JavaReturnOf(string signature)
        {
            if (string.IsNullOrWhiteSpace(signature)) return "void";
            Match m = Regex.Match(signature, @"(?:public|private|protected)?\s*(?<ret>[\w\.]+(?:<[^<>]+>)?)\s+\w+\s*\(");
            return m.Success ? m.Groups["ret"].Value : "void";
        }

        /// <summary>读 model 包下已生成的类，得到 "类名 → (字段名 → Java 类型)"，用于结果集到 setter 的映射。</summary>
        private static Dictionary<string, IDictionary<string, string>> LoadModels(string javaRoot)
        {
            var map = new Dictionary<string, IDictionary<string, string>>(StringComparer.Ordinal);
            try
            {
                foreach (string dir in Directory.GetDirectories(javaRoot, "model", SearchOption.AllDirectories))
                {
                    foreach (string file in Directory.GetFiles(dir, "*.java"))
                    {
                        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (Match f in DtoField.Matches(File.ReadAllText(file)))
                            fields[f.Groups["name"].Value] = f.Groups["type"].Value;
                        map[Path.GetFileNameWithoutExtension(file)] = fields;
                    }
                }
            }
            catch { }
            return map;
        }

        /// <summary>页面 / 窗体事件处理器：逻辑属于前端，服务端只留一个说明桩。</summary>
        private static bool LooksLikeUiHandler(string csBody)
        {
            if (string.IsNullOrWhiteSpace(csBody)) return false;
            return Regex.IsMatch(csBody, @"\bMessageBox\.|\bthis\.|\.Text\b|\.Checked\b|\bItems\.|\bSelectedIndex\b")
                || Regex.IsMatch(csBody, @"\b(Txt|Btn|Lbl|Chk|Rad|Cmb|Dgv|Lsv|Pnl|Grp|Pic|Tsm|Mnu|Tab)\w*");
        }

        private static string BuildUiStub(string signature, string csBody)
        {
            string returnType = "Object";
            Match rt = Regex.Match(signature, @"^\s*public\s+(?<t>[\w\.<>\[\]]+)\s+\w+\s*\(");
            if (rt.Success) returnType = rt.Groups["t"].Value;

            var sb = new StringBuilder();
            sb.AppendLine("// 原事件逻辑已迁移到前端页面，服务端不再重复实现");
            foreach (string line in csBody.Replace("\r", string.Empty).Split('\n'))
                sb.AppendLine("// " + line.TrimEnd());

            switch (returnType)
            {
                case "void": break;
                case "boolean": case "Boolean": sb.AppendLine("return false;"); break;
                case "int": case "Integer": case "long": case "Long": case "double": case "Double": sb.AppendLine("return 0;"); break;
                case "String": sb.AppendLine("return null;"); break;
                default: sb.AppendLine("return null;"); break;
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>把模板里的 C# 原文从 // 注释里剥出来；第一行"原始 C#"是元信息，丢掉。</summary>
        private static string ExtractCSharp(string block)
        {
            var lines = new List<string>();
            foreach (string raw in block.Replace("\r", string.Empty).Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("//", StringComparison.Ordinal)) continue;

                string content = line.Substring(2).TrimStart();
                if (content.StartsWith("原始 C#", StringComparison.Ordinal)) continue;
                lines.Add(content);
            }

            // 剥不出内容说明这个块不是模板生成的，退回原文
            string text = string.Join("\n", lines).Trim();
            return string.IsNullOrWhiteSpace(text) ? block : text;
        }

        private static bool IsAlreadyTranslated(string body)
        {
            return body.IndexOf("由 AI 翻译", StringComparison.Ordinal) >= 0
                || body.IndexOf("由规则翻译", StringComparison.Ordinal) >= 0
                || body.IndexOf("由前端迁移翻译", StringComparison.Ordinal) >= 0;
        }

        private static string FindSignature(string text, int index)
        {
            int start = text.LastIndexOf("\n    public ", index, StringComparison.Ordinal);
            if (start < 0) return "public Object method()";
            int end = text.IndexOf('{', start);
            if (end < 0 || end > index) return "public Object method()";
            return text.Substring(start + 1, end - start - 1).Trim();
        }

        private class DtoInfo
        {
            public string ParamName { get; set; }
            public string Describe { get; set; } = string.Empty;
            public Dictionary<string, string> Getters { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> ParamTypes { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 方法签名里的参数类型（String name、List&lt;Integer&gt; scores）。
        /// 规则转译靠它判断 .Length 该变 .length() 还是 .length，以及 foreach 的元素类型。
        /// </summary>
        private static Dictionary<string, string> DescribeParams(string signature)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int open = signature.IndexOf('(');
            int close = signature.LastIndexOf(')');
            if (open < 0 || close <= open) return map;

            string inner = signature.Substring(open + 1, close - open - 1);
            foreach (Match m in Regex.Matches(inner, @"(?<type>[A-Za-z_][\w\.<>\[\]]*)\s+(?<name>\w+)\s*(?=[,)]|$)"))
                map[m.Groups["name"].Value] = m.Groups["type"].Value;
            return map;
        }

        /// <summary>把方法入参 DTO 的字段读出来：既给模型看"只能引用这些"，也给规则转译生成 getter。</summary>
        private static DtoInfo DescribeFields(string javaRoot, string signature)
        {
            var info = new DtoInfo();
            info.ParamTypes = DescribeParams(signature);

            Match p = ParamType.Match(signature);
            if (!p.Success) return info;

            info.ParamName = p.Groups["var"].Value;
            string type = p.Groups["type"].Value;

            string dtoFile = Directory.GetFiles(javaRoot, type + ".java", SearchOption.AllDirectories)
                .FirstOrDefault(f => f.IndexOf(Path.DirectorySeparatorChar + "dto" + Path.DirectorySeparatorChar) >= 0);
            if (dtoFile == null)
            {
                info.ParamName = null;
                return info;
            }

            var names = new List<string>();
            foreach (Match f in DtoField.Matches(File.ReadAllText(dtoFile)))
            {
                string fieldName = f.Groups["name"].Value;
                string fieldType = f.Groups["type"].Value;
                names.Add(fieldName + " (" + fieldType + ")");
                info.Getters[fieldName] = "get" + char.ToUpperInvariant(fieldName[0]) + fieldName.Substring(1);
            }

            info.Describe = string.Join(", ", names);
            return info;
        }

        private static string Cleanup(string raw)
        {
            if (raw == null) return null;
            string s = raw.Trim();

            // 去掉模型习惯加的 markdown 围栏
            if (s.StartsWith("```", StringComparison.Ordinal))
            {
                int firstLineEnd = s.IndexOf('\n');
                if (firstLineEnd > 0) s = s.Substring(firstLineEnd + 1);
                int fence = s.LastIndexOf("```", StringComparison.Ordinal);
                if (fence >= 0) s = s.Substring(0, fence);
            }

            // 万一模型把整个方法签名也返回了，截掉签名行
            if (s.StartsWith("public ", StringComparison.Ordinal) || s.StartsWith("@Override", StringComparison.Ordinal))
            {
                int brace = s.IndexOf('{');
                if (brace > 0) s = s.Substring(brace + 1);
                int lastBrace = s.LastIndexOf('}');
                if (lastBrace > 0) s = s.Substring(0, lastBrace);
            }

            return s.Trim();
        }
    }
}