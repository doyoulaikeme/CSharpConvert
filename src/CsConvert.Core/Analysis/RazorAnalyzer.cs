using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsConvert.Ir;

namespace CsConvert.Analysis
{
    /// <summary>
    /// ASP.NET MVC / Razor Pages 视图适配器：把 .cshtml 读成页面规格。
    /// 不做 Razor 语法翻译，只抽"用户看得见的东西"——表单字段、按钮、表格列、标题，
    /// 交给 VuePageWriter 生成等价页面；表单提交的目标 Action 直接复用已抽出的 ApiSpec 路由。
    /// </summary>
    public class RazorAnalyzer
    {
        private static readonly Regex FormRegex = new Regex(@"<form\b(?<attrs>[^>]*)>(?<body>[\s\S]*?)</form>", RegexOptions.IgnoreCase);
        private static readonly Regex InputRegex = new Regex(@"<input\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase);
        private static readonly Regex TextareaRegex = new Regex(@"<textarea\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase);
        private static readonly Regex SelectRegex = new Regex(@"<select\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase);
        private static readonly Regex LabelRegex = new Regex(@"<label\b(?<attrs>[^>]*)>(?<text>[^<]*)</label>", RegexOptions.IgnoreCase);
        private static readonly Regex TableRegex = new Regex(@"<table\b[^>]*>(?<body>[\s\S]*?)</table>", RegexOptions.IgnoreCase);
        private static readonly Regex ThRegex = new Regex(@"<th\b[^>]*>(?<text>[\s\S]*?)</th>", RegexOptions.IgnoreCase);
        private static readonly Regex TdPropRegex = new Regex(@"@(?:item|Model|m)\.(?<p>\w+)", RegexOptions.IgnoreCase);
        private static readonly Regex ButtonRegex = new Regex(@"<button\b(?<attrs>[^>]*)>(?<text>[\s\S]*?)</button>", RegexOptions.IgnoreCase);
        private static readonly Regex SubmitRegex = new Regex(@"<input\b(?<attrs>[^>]*type\s*=\s*""(?:submit|button)""[^>]*)>", RegexOptions.IgnoreCase);

        public void Analyze(ProjectIr ir, List<string> cshtmlFiles)
        {
            foreach (string file in cshtmlFiles)
            {
                string text;
                try { text = File.ReadAllText(file); } catch { continue; }
                if (string.IsNullOrWhiteSpace(text)) continue;

                string viewName = Path.GetFileNameWithoutExtension(file);
                // Views/Account/Login.cshtml → Account/Login，避免不同控制器的同名视图打架
                string folder = Path.GetFileName(Path.GetDirectoryName(file) ?? string.Empty);
                if (!string.Equals(folder, "Views", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(folder, "Pages", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(folder))
                    viewName = folder + viewName;

                if (ir.Pages.Any(p => string.Equals(p.Name, viewName, StringComparison.OrdinalIgnoreCase))) continue;

                var page = new PageSpec
                {
                    Name = viewName,
                    Title = ReadTitle(text, viewName),
                    Route = "/" + Naming.Kebab(viewName),
                    SourceFile = file
                };

                var labels = ReadLabels(text);
                var fields = new List<ControlNode>();
                var formSpans = new List<Tuple<int, int>>();

                foreach (Match m in FormRegex.Matches(text))
                {
                    string attrs = m.Groups["attrs"].Value;
                    string body = m.Groups["body"].Value;
                    string action = ReadAttr(attrs, "asp-action") ?? ReadActionPath(attrs) ?? viewName;
                    string method = (ReadAttr(attrs, "method") ?? "post").ToUpperInvariant();
                    if (method != "GET" && method != "POST") method = "POST";

                    formSpans.Add(Tuple.Create(m.Index, m.Index + m.Length));

                    CollectInputs(body, labels, fields, page);
                    AddAction(ir, page, action, method, viewName, ReadSubmitLabel(body));
                }

                // 表单外的字段（筛选栏、Razor Pages 的 PageModel 绑定）
                CollectInputs(text, labels, fields, page);

                // 表格 → DataGridView + 列
                int gridIndex = 0;
                foreach (Match t in TableRegex.Matches(text))
                {
                    var headers = ThRegex.Matches(t.Groups["body"].Value)
                        .Cast<Match>()
                        .Select(x => StripTags(x.Groups["text"].Value))
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .ToList();
                    if (headers.Count == 0) continue;

                    var props = TdPropRegex.Matches(t.Groups["body"].Value)
                        .Cast<Match>()
                        .Select(x => x.Groups["p"].Value)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var grid = new ControlNode
                    {
                        Type = "DataGridView",
                        Name = "grid" + viewName + (gridIndex == 0 ? string.Empty : gridIndex.ToString()),
                        Text = headers.Count > 0 ? string.Join(" / ", headers.Take(3)) : viewName
                    };
                    gridIndex++;

                    for (int i = 0; i < headers.Count; i++)
                    {
                        string prop = i < props.Count ? props[i] : Naming.Kebab(headers[i]).Replace("-", "_");
                        grid.Children.Add(new ControlNode
                        {
                            Type = "DataGridViewColumn",
                            Name = prop,
                            Text = headers[i]
                        });
                    }
                    page.Controls.Add(grid);
                }

                // 按钮（没有 form 包裹的独立按钮也要能点；表单里的提交按钮已随 action 一起登记）
                foreach (Match b in ButtonRegex.Matches(text))
                {
                    string attrs = b.Groups["attrs"].Value;
                    // 表单里的提交按钮已随表单 action 登记；type="button"（取消/打印）仍要单独算
                    if (InSpans(formSpans, b.Index) && IsSubmitButton(attrs)) continue;
                    // 浏览器本地行为（window.print()）由生成器统一给打印按钮，不重复登记
                    if (attrs.IndexOf("print(", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    string label = StripTags(b.Groups["text"].Value);
                    if (string.IsNullOrWhiteSpace(label)) continue;
                    string action = ReadAttr(attrs, "asp-action") ?? ActionNameFromLabel(label, page);
                    AddButton(ir, page, action, label, "post", viewName);
                }
                foreach (Match b in SubmitRegex.Matches(text))
                {
                    if (InSpans(formSpans, b.Index)) continue;
                    string attrs = b.Groups["attrs"].Value;
                    string label = ReadAttr(attrs, "value");
                    if (string.IsNullOrWhiteSpace(label)) continue;
                    string action = ReadAttr(attrs, "asp-action") ?? ActionNameFromLabel(label, page);
                    AddButton(ir, page, action, label, "post", viewName);
                }

                page.Controls.AddRange(fields);
                ir.Pages.Add(page);
            }
        }

        // ---------- 字段 ----------

        private static void CollectInputs(string text, Dictionary<string, string> labels, List<ControlNode> fields, PageSpec page)
        {
            foreach (Match m in InputRegex.Matches(text))
            {
                string attrs = m.Groups["attrs"].Value;
                string type = (ReadAttr(attrs, "type") ?? "text").ToLowerInvariant();
                if (type == "hidden" || type == "submit" || type == "button" || type == "reset") continue;

                string name = ReadAttr(attrs, "asp-for") ?? ReadAttr(attrs, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                AddField(fields, page, name, labels, type == "checkbox" ? "CheckBox" : "TextBox");
            }

            foreach (Match m in TextareaRegex.Matches(text))
            {
                string name = ReadAttr(m.Groups["attrs"].Value, "asp-for") ?? ReadAttr(m.Groups["attrs"].Value, "name");
                if (!string.IsNullOrWhiteSpace(name)) AddField(fields, page, name, labels, "TextBox");
            }

            foreach (Match m in SelectRegex.Matches(text))
            {
                string name = ReadAttr(m.Groups["attrs"].Value, "asp-for") ?? ReadAttr(m.Groups["attrs"].Value, "name");
                if (!string.IsNullOrWhiteSpace(name)) AddField(fields, page, name, labels, "ComboBox");
            }
        }

        private static void AddField(List<ControlNode> fields, PageSpec page, string rawName, Dictionary<string, string> labels, string type)
        {
            string name = rawName.Trim().Split('.').Last();
            if (fields.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) return;

            string label;
            if (!labels.TryGetValue(rawName, out label) && !labels.TryGetValue(name, out label)) label = name;

            var node = new ControlNode { Type = type, Name = name, Text = label };
            fields.Add(node);
        }

        private static Dictionary<string, string> ReadLabels(string text)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in LabelRegex.Matches(text))
            {
                string forName = ReadAttr(m.Groups["attrs"].Value, "asp-for") ?? ReadAttr(m.Groups["attrs"].Value, "for");
                string label = StripTags(m.Groups["text"].Value);
                if (string.IsNullOrWhiteSpace(forName) || string.IsNullOrWhiteSpace(label)) continue;
                map[forName] = label;
            }
            return map;
        }

        // ---------- 动作 ----------

        private static void AddAction(ProjectIr ir, PageSpec page, string actionName, string httpMethod, string viewName, string label = null)
        {
            actionName = NormalizeAction(actionName);
            if (string.IsNullOrEmpty(actionName)) return;
            if (page.Actions.Any(a => string.Equals(a.Name, actionName, StringComparison.OrdinalIgnoreCase))) return;

            ApiSpec api = FindApi(ir, actionName);
            page.Actions.Add(new ActionSpec
            {
                Name = actionName,
                Control = "btn" + actionName,
                Event = "Click",
                HttpMethod = api != null ? api.HttpMethod : httpMethod,
                Route = api != null ? api.Route : null,
                External = api != null,
                ReturnType = "void"
            });

            AddButton(ir, page, actionName, string.IsNullOrWhiteSpace(label) ? actionName : label, httpMethod, viewName, false);
        }

        /// <summary>表单里第一个提交按钮的文字，拿来当按钮 Caption；MVC 里通常是"登录""保存"。</summary>
        private static string ReadSubmitLabel(string body)
        {
            Match m = ButtonRegex.Match(body);
            if (m.Success)
            {
                string t = StripTags(m.Groups["text"].Value);
                if (!string.IsNullOrWhiteSpace(t)) return t;
            }
            m = SubmitRegex.Match(body);
            if (m.Success)
            {
                string v = ReadAttr(m.Groups["attrs"].Value, "value");
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return null;
        }

        private static bool InSpans(List<Tuple<int, int>> spans, int index)
        {
            return spans.Any(s => index >= s.Item1 && index < s.Item2);
        }

        private static bool IsSubmitButton(string attrs)
        {
            string type = ReadAttr(attrs, "type");
            return string.IsNullOrEmpty(type) || type.Equals("submit", StringComparison.OrdinalIgnoreCase);
        }

        private static void AddButton(ProjectIr ir, PageSpec page, string actionName, string label, string httpMethod, string viewName, bool registerAction = true)
        {
            actionName = NormalizeAction(actionName);
            if (string.IsNullOrEmpty(actionName)) return;

            string control = "btn" + actionName;
            if (page.Controls.Any(c => string.Equals(c.Name, control, StringComparison.OrdinalIgnoreCase)
                                       && c.Type == "Button")) return;

            page.Controls.Add(new ControlNode
            {
                Type = "Button",
                Name = control,
                Text = label,
                Handler = actionName,
                EventName = "Click"
            });

            if (registerAction && !page.Actions.Any(a => string.Equals(a.Name, actionName, StringComparison.OrdinalIgnoreCase)))
            {
                ApiSpec api = FindApi(ir, actionName);
                page.Actions.Add(new ActionSpec
                {
                    Name = actionName,
                    Control = control,
                    Event = "Click",
                    HttpMethod = api != null ? api.HttpMethod : httpMethod,
                    Route = api != null ? api.Route : null,
                    External = api != null
                });
            }
        }

        private static ApiSpec FindApi(ProjectIr ir, string methodName)
        {
            return ir.Apis.FirstOrDefault(a => string.Equals(a.Method, methodName, StringComparison.OrdinalIgnoreCase));
        }

        private static string NormalizeAction(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            int slash = s.LastIndexOf('/');
            if (slash >= 0) s = s.Substring(slash + 1);
            return Regex.IsMatch(s, @"^[A-Za-z_]\w*$") ? s : null;
        }

        /// <summary>中文按钮文字（"查询"）没法当方法名，退回 Action1/Action2，生成出来的接口标成待人工接。</summary>
        private static string ActionNameFromLabel(string label, PageSpec page)
        {
            if (!string.IsNullOrWhiteSpace(label) && Regex.IsMatch(label, @"^[A-Za-z][A-Za-z0-9_]*$"))
                return char.ToUpperInvariant(label[0]) + label.Substring(1);

            int n = page.Controls.Count(c => c.Type == "Button") + 1;
            return "Action" + n;
        }

        // ---------- 文本工具 ----------

        private static string ReadTitle(string text, string fallback)
        {
            Match m = Regex.Match(text, @"ViewData\s*\[\s*""Title""\s*\]\s*=\s*""(?<t>[^""]+)""", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups["t"].Value.Trim();

            m = Regex.Match(text, @"<h[1-3][^>]*>(?<t>[^<]+)</h[1-3]>", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string t = StripTags(m.Groups["t"].Value);
                if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            }

            m = Regex.Match(text, @"<title>(?<t>[^<]+)</title>", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string t = StripTags(m.Groups["t"].Value);
                if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            }
            return fallback;
        }

        private static string ReadAttr(string attrs, string name)
        {
            if (string.IsNullOrEmpty(attrs)) return null;
            Match m = Regex.Match(attrs, name.Replace(".", @"\.") + @"\s*=\s*""(?<v>[^""]*)""", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups["v"].Value.Trim() : null;
        }

        private static string ReadActionPath(string attrs)
        {
            string action = ReadAttr(attrs, "action");
            if (string.IsNullOrWhiteSpace(action)) return null;
            string clean = action.Trim().TrimStart('~').TrimStart('/');
            return string.IsNullOrWhiteSpace(clean) ? null : clean;
        }

        private static string StripTags(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string s = Regex.Replace(html, @"<[^>]+>", string.Empty);
            s = s.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
    }
}