using System;

namespace CsConvert.Analysis
{
    /// <summary>命名工具：把 btnLogin_Click 这类事件名还原成可读的动作名。</summary>
    public static class Naming
    {
        /// <summary>btnLogin_Click + control=btnLogin + event=Click → login</summary>
        public static string ActionBase(string handler, string control, string eventName)
        {
            string name = handler ?? "action";

            if (!string.IsNullOrEmpty(eventName))
            {
                string suffix = "_" + eventName;
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - suffix.Length);
            }

            // btnLogin_Click 去掉 _Click 后就是控件名，直接以控件名为基础
            if (!string.IsNullOrEmpty(control) && name.StartsWith(control, StringComparison.OrdinalIgnoreCase))
                name = control;

            name = name.Trim('_');

            // 去掉控件前缀（btn/txt/cmb...）
            foreach (string prefix in new[] { "btn", "txt", "tb", "cmb", "cbo", "chk", "dtp", "num", "lbl", "mi" })
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length)
                {
                    name = name.Substring(prefix.Length);
                    break;
                }
            }

            name = name.Trim('_');
            return name.Length == 0 ? (handler ?? "action") : name;
        }

        public static string Kebab(string name)
        {
            if (string.IsNullOrEmpty(name)) return "action";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0 && name[i - 1] != '-' && !char.IsUpper(name[i - 1])) sb.Append('-');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else if (c == '_' || c == ' ') sb.Append('-');
                else sb.Append(c);
            }
            string s = sb.ToString().Trim('-');
            return s.Length == 0 ? "action" : s;
        }
    }
}