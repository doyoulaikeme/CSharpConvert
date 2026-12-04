using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsConvert.Ir;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CsConvert.Analysis
{
    /// <summary>
    /// ASP.NET（Web API / MVC）适配器：Controller → ApiSpec，基本 1:1 映射。
    /// </summary>
    public class AspNetAnalyzer
    {
        private static readonly string[] HttpVerbs = { "HttpGet", "HttpPost", "HttpPut", "HttpDelete", "HttpPatch" };

        public void Analyze(ProjectIr ir, List<string> files, bool mvcConvention = false)
        {
            CodeIndex index = CodeIndex.Build(files);

            foreach (IndexedClass cls in index.Classes)
            {
                bool isController = cls.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)
                    || cls.BaseTypes.Any(b => b.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0)
                    || cls.Attributes.Any(a => a.IndexOf("ApiController", StringComparison.OrdinalIgnoreCase) >= 0);

                if (!isController) continue;

                // ControllerBase + [ApiController] = 纯 Web API；继承 Controller 的是 MVC 视图控制器，
                // 即便工程是 .NET Core / SDK.Web 也要按约定路由处理
                bool hasApiController = cls.Attributes.Any(a => a.IndexOf("ApiController", StringComparison.OrdinalIgnoreCase) >= 0);
                bool mvcClass = !hasApiController && cls.BaseTypes.Any(IsMvcControllerBase);
                bool useConvention = mvcConvention || mvcClass;

                string controllerName = cls.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)
                    ? cls.Name.Substring(0, cls.Name.Length - "Controller".Length)
                    : cls.Name;

                // Web API / Core 默认 api/{controller}；MVC 走约定路由 {controller}/{action}
                string classRoute = ReadRoute(cls.Attributes)
                                    ?? (useConvention ? controllerName.ToLowerInvariant() : "api/" + controllerName.ToLowerInvariant());
                classRoute = classRoute.Replace("[controller]", controllerName.ToLowerInvariant()).Trim('/');

                foreach (IndexedMethod m in cls.Methods)
                {
                    if (m.Attributes.Any(a => a.IndexOf("NonAction", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    if (m.Name.StartsWith("get_") || m.Name.StartsWith("set_")) continue;

                    string verb = "GET";
                    string route = null;

                    foreach (string attr in m.Attributes)
                    {
                        foreach (string httpVerb in HttpVerbs)
                        {
                            if (attr.StartsWith(httpVerb, StringComparison.OrdinalIgnoreCase))
                            {
                                verb = httpVerb.Substring(4).ToUpperInvariant();
                                route = ReadRoute(new[] { attr });
                            }
                        }
                        if (attr.StartsWith("Route", StringComparison.OrdinalIgnoreCase) && route == null)
                            route = ReadRoute(new[] { attr });
                    }

                    // MVC 的 action 返回视图就是"打开页面"，不是接口
                    if (useConvention && route == null && m.Params.Count == 0 && IsViewResult(m.ReturnType))
                        continue;

                    // 没有特性但有参数对象 → 大概率是 POST
                    if (verb == "GET" && m.Params.Any(p => !IsSimpleType(p.Type))) verb = "POST";

                    // MVC 约定路由：{controller}/{action}；带特性路由的照特性走
                    string actionRoute = route != null
                        ? "/" + classRoute + "/" + route.Trim('/')
                        : useConvention
                            ? "/" + classRoute + "/" + m.Name.ToLowerInvariant()
                            : "/" + classRoute;

                    if (route != null || useConvention)
                        actionRoute = actionRoute.Replace("[action]", m.Name.ToLowerInvariant());

                    actionRoute = NormalizeRoute(actionRoute);

                    ir.Apis.Add(new ApiSpec
                    {
                        Controller = controllerName,
                        Method = m.Name,
                        HttpMethod = verb,
                        Route = actionRoute,
                        ReturnType = m.ReturnType,
                        Body = m.Body,
                        SourceFile = m.FilePath,
                        Params = m.Params.Select(p => new ParamSpec(p.Type, p.Name)).ToList()
                    });
                }
            }

            CollectParamModels(ir, index);
        }

        private static bool IsMvcControllerBase(string baseType)
        {
            if (string.IsNullOrEmpty(baseType)) return false;
            string name = baseType.Contains(".") ? baseType.Substring(baseType.LastIndexOf('.') + 1) : baseType;
            return string.Equals(name, "Controller", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Java 的 @PathVariable 不认 {id:int} / {id?} 这类约束，统一还原成 {id}。</summary>
        private static string NormalizeRoute(string route)
        {
            if (string.IsNullOrEmpty(route)) return route;
            string r = Regex.Replace(route, @"\{(?<name>[^}:?]+)(?::[^}]*)?\??\}", "{${name}}");
            return Regex.Replace(r, @"/{2,}", "/");
        }

        private static bool IsViewResult(string returnType)
        {
            if (string.IsNullOrEmpty(returnType)) return false;
            return returnType.IndexOf("ViewResult", StringComparison.OrdinalIgnoreCase) >= 0
                || returnType.IndexOf("PartialViewResult", StringComparison.OrdinalIgnoreCase) >= 0
                || Regex.IsMatch(returnType, @"\b(IActionResult|ActionResult)\b", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// .NET 6+ 的 Minimal API：Program.cs 里 app.MapGet("/api/x", ...) 这种写法没有 Controller，
        /// 单独按行扫出来当接口；lambda 体整段留作待翻译原文。
        /// </summary>
        public void CollectMinimalApis(ProjectIr ir, List<string> files)
        {
            // MapGet("/api/x/{id}", (int id, Repo repo) => ...)
            var pattern = new Regex(
                @"\b(?:app|endpoints|group)\s*\.\s*Map(?<verb>Get|Post|Put|Delete|Patch)\s*\(\s*""(?<route>[^""]+)""\s*,?\s*(?:\((?<params>[^()]*)\))?[^;]{0,400};",
                RegexOptions.IgnoreCase);

            foreach (string file in files)
            {
                string text;
                try { text = File.ReadAllText(file); } catch { continue; }
                if (text.IndexOf(".Map", StringComparison.OrdinalIgnoreCase) < 0) continue;

                foreach (Match m in pattern.Matches(text))
                {
                    string route = NormalizeRoute(m.Groups["route"].Value.Trim());
                    if (!route.StartsWith("/")) route = "/" + route;
                    if (ir.Apis.Any(a => string.Equals(a.Route, route, StringComparison.OrdinalIgnoreCase))) continue;

                    string verb = m.Groups["verb"].Value.ToUpperInvariant();
                    string name = MethodNameFromRoute(route, verb);

                    // 路由里的 {id} 必须有同名入参，否则生成出来的 Java 方法签名对不上
                    var ps = ParseLambdaParams(m.Groups["params"].Value);
                    var pathVars = Regex.Matches(route, @"\{(?<n>[^}]+)\}").Cast<Match>().Select(x => x.Groups["n"].Value).ToList();
                    foreach (string pv in pathVars)
                    {
                        if (!ps.Any(p => string.Equals(p.Name, pv, StringComparison.OrdinalIgnoreCase)))
                            ps.Add(new ParamSpec("int", pv));
                    }

                    ir.Apis.Add(new ApiSpec
                    {
                        Controller = "MinimalApi",
                        Method = name,
                        HttpMethod = verb,
                        Route = route,
                        ReturnType = "Object",
                        Body = m.Value,
                        SourceFile = file,
                        Params = ps
                    });
                }
            }
        }

        /// <summary>解析 lambda 入参列表：跳过 DI 注入的仓储/服务/日志，只保留真正的请求参数。</summary>
        private static List<ParamSpec> ParseLambdaParams(string raw)
        {
            var list = new List<ParamSpec>();
            if (string.IsNullOrWhiteSpace(raw)) return list;

            foreach (string part in raw.Split(','))
            {
                string[] tokens = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2) continue;

                string type = tokens[0];
                string name = tokens[tokens.Length - 1];

                if (Regex.IsMatch(type, @"Repository|Service|DbContext|ILogger|IConfiguration|HttpContext", RegexOptions.IgnoreCase))
                    continue;

                list.Add(new ParamSpec(StripNullable(type), name));
            }
            return list;
        }

        private static string StripNullable(string type)
        {
            if (string.IsNullOrEmpty(type)) return type;
            string t = type.Trim();
            if (t.EndsWith("?")) t = t.Substring(0, t.Length - 1);
            // 生成器按 C# 类型名做映射，这里只去掉命名空间前缀
            return t.Contains(".") ? t.Substring(t.LastIndexOf('.') + 1) : t;
        }

        private static string MethodNameFromRoute(string route, string verb)
        {
            var parts = route.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.StartsWith("{") && !p.Equals("api", StringComparison.OrdinalIgnoreCase))
                .ToList();

            string tail = parts.Count > 0 ? parts[parts.Count - 1] : "root";
            string name = Regex.Replace(tail, @"[^\w]", " ");
            var words = name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
            string pascal = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w.Substring(1) : string.Empty)));
            if (string.IsNullOrEmpty(pascal)) pascal = "Root";

            string prefix = verb.Substring(0, 1) + verb.Substring(1).ToLowerInvariant();
            return prefix + pascal;
        }

        /// <summary>接口入参里的复杂类型（PatientDto 等）登记成 ModelSpec，供生成 Java DTO 使用。</summary>
        private static void CollectParamModels(ProjectIr ir, CodeIndex index)
        {
            var known = new HashSet<string>(
                ir.Models.Select(m => m.Class ?? string.Empty), StringComparer.OrdinalIgnoreCase);

            foreach (ApiSpec api in ir.Apis)
            {
                foreach (ParamSpec p in api.Params)
                {
                    if (IsSimpleType(p.Type)) continue;

                    string type = p.Type.TrimEnd('?');
                    if (type.IndexOf('<') >= 0 || type.EndsWith("[]")) continue;
                    if (!known.Add(type)) continue;

                    var model = new ModelSpec { Class = type };
                    IndexedClass cls = index.FindClass(type);
                    if (cls != null)
                    {
                        foreach (IndexedProperty prop in cls.Properties)
                            model.Properties.Add(new PropertySpec(prop.Type, prop.Name));
                    }
                    ir.Models.Add(model);
                }
            }
        }

        private static bool IsSimpleType(string type)
        {
            string t = type.TrimEnd('?');
            return t == "string" || t == "int" || t == "long" || t == "bool" || t == "double" || t == "decimal"
                || t == "DateTime" || t == "Guid" || t == "short" || t == "float";
        }

        private static string ReadRoute(IEnumerable<string> attributes)
        {
            foreach (string attr in attributes)
            {
                Match m = Regex.Match(attr, @"Route\s*\(\s*""(?<r>[^""]*)""");
                if (m.Success) return m.Groups["r"].Value;
                Match t = Regex.Match(attr, @"(?:HttpGet|HttpPost|HttpPut|HttpDelete|HttpPatch)\s*\(\s*""(?<r>[^""]*)""");
                if (t.Success) return t.Groups["r"].Value;
            }
            return null;
        }
    }
}