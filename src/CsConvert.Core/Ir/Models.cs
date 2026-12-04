using System.Collections.Generic;

namespace CsConvert.Ir
{
    public enum SourceProjectType
    {
        Unknown = 0,
        WinForms,
        Wpf,
        AspNetWebApi,
        AspNetMvc,
        WebForms,
        ClassLibrary
    }

    /// <summary>UI 控件节点（页面规格的最小单位）。</summary>
    public class ControlNode
    {
        public string Type { get; set; }       // Button / TextBox / DataGridView ...
        public string Name { get; set; }       // 控件名，同时作为前端字段名
        public string Text { get; set; }       // 显示文本 / 标签
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string Binding { get; set; }    // WPF 的 Binding 路径
        public string Command { get; set; }    // WPF 的 Command 绑定
        public string EventName { get; set; }  // Click / TextChanged
        public string Handler { get; set; }    // 事件处理方法名，如 btnLogin_Click
        public List<ControlNode> Children { get; set; } = new List<ControlNode>();
    }

    /// <summary>一次用户操作：WinForms 的事件、WPF 的 Command、Web 的 Action。</summary>
    public class ActionSpec
    {
        public string Id { get; set; }         // 唯一标识，用于生成标记与回填
        public string Name { get; set; }       // btnLogin_Click
        public string Control { get; set; }    // btnLogin
        public string Event { get; set; }      // Click
        public string Signature { get; set; }  // 原始 C# 签名
        public string Body { get; set; }       // 原始 C# 方法体
        public string HttpMethod { get; set; } = "POST";
        public string Route { get; set; }      // /api/login/login
        /// <summary>true 表示路由由已有 Controller（ApiSpec）提供，页面不再单独生成同名接口</summary>
        public bool External { get; set; }
        public List<ParamSpec> Params { get; set; } = new List<ParamSpec>();
        public string ReturnType { get; set; } = "void";
    }

    public class ParamSpec
    {
        public string Type { get; set; }
        public string Name { get; set; }

        public ParamSpec() { }
        public ParamSpec(string type, string name) { Type = type; Name = name; }
    }

    public class PageSpec
    {
        public string Name { get; set; }        // LoginForm
        public string Title { get; set; }       // 窗体标题
        public string Route { get; set; }       // /login
        public string SourceFile { get; set; }
        public List<ControlNode> Controls { get; set; } = new List<ControlNode>();
        public List<ActionSpec> Actions { get; set; } = new List<ActionSpec>();
    }

    public class ApiSpec
    {
        public string Controller { get; set; }
        public string Method { get; set; }
        public string HttpMethod { get; set; }
        public string Route { get; set; }
        public string ReturnType { get; set; }
        public string Body { get; set; }
        public string SourceFile { get; set; }
        public List<ParamSpec> Params { get; set; } = new List<ParamSpec>();
    }

    public class ServiceSpec
    {
        public string Class { get; set; }
        public string Namespace { get; set; }
        public List<MethodSpec> Methods { get; set; } = new List<MethodSpec>();
    }

    public class MethodSpec
    {
        public string Name { get; set; }
        public string Signature { get; set; }
        public string ReturnType { get; set; }
        public string Body { get; set; }
        public List<ParamSpec> Params { get; set; } = new List<ParamSpec>();
    }

    public class ModelSpec
    {
        public string Class { get; set; }
        public List<PropertySpec> Properties { get; set; } = new List<PropertySpec>();
    }

    public class PropertySpec
    {
        public string Type { get; set; }
        public string Name { get; set; }

        public PropertySpec() { }
        public PropertySpec(string type, string name) { Type = type; Name = name; }
    }

    public class SqlSpec
    {
        public string Owner { get; set; }       // 出处：页面名或类名.方法
        public string SourceStatement { get; set; }   // 原 T-SQL 原文
        public string Statement { get; set; }   // 转换后的 MySQL 语句
        public List<string> Parameters { get; set; } = new List<string>();
        public List<string> Tables { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public bool Converted { get; set; }
    }

    public class UnsupportedSpec
    {
        public string Kind { get; set; }        // 报表 / 打印 / 串口 / 图表 ...
        public string Name { get; set; }
        public string Reason { get; set; }
        /// <summary>Replace = 有开源替代并已生成代码；Manual = 只能人工重写；Drop = 建议下线</summary>
        public string Decision { get; set; } = "Manual";
        public string Target { get; set; }      // 替换目标，例如 EasyExcel + OpenPDF
        public string Note { get; set; }        // 替代后仍需注意的点
    }

    public class ProjectIr
    {
        public string RootPath { get; set; }
        public string ProjectName { get; set; }
        public SourceProjectType Type { get; set; }
        public List<PageSpec> Pages { get; set; } = new List<PageSpec>();
        public List<ApiSpec> Apis { get; set; } = new List<ApiSpec>();
        public List<ServiceSpec> Services { get; set; } = new List<ServiceSpec>();
        public List<ModelSpec> Models { get; set; } = new List<ModelSpec>();
        public List<SqlSpec> Sqls { get; set; } = new List<SqlSpec>();
        public List<UnsupportedSpec> Unsupported { get; set; } = new List<UnsupportedSpec>();
    }
}