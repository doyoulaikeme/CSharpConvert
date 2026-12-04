using System;
using System.Collections.Generic;

namespace ServiceDemo
{
    /// <summary>
    /// 典型的"纯逻辑"服务类：没有数据库、没有第三方控件，
    /// 这类方法最应该被规则引擎零成本翻掉，而不是全丢给模型。
    /// </summary>
    public class BillingService
    {
        public string MaskName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "匿名";
            }

            if (name.Length <= 1)
            {
                return name + "**";
            }

            return name.Substring(0, 1) + "**";
        }

        public string NormalizeKeyword(string keyword)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                return "";
            }

            return keyword.Trim().ToLower().Replace(" ", "");
        }

        public bool IsValidPhone(string phone)
        {
            if (string.IsNullOrEmpty(phone))
            {
                return false;
            }

            string value = phone.Trim();
            if (value.Length != 11)
            {
                return false;
            }

            return value.StartsWith("1");
        }

        public string BuildTip(int code)
        {
            if (code == 0)
            {
                return "成功";
            }
            else if (code == 401)
            {
                return "未登录";
            }

            return "未知错误：" + code;
        }

        public void EnsurePositive(int value)
        {
            if (value <= 0)
            {
                throw new ArgumentException("数量必须大于 0");
            }
        }

        public string Describe(string userName, int level)
        {
            string title = level >= 5 ? "资深" : "普通";
            return $"员工 {userName} 等级 {level}（{title}）";
        }

        public int CountWords(string text)
        {
            string[] parts = text.Split(',');
            int count = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(parts[i]))
                {
                    count++;
                }
            }

            return count;
        }

        // 下面几个覆盖集合 / switch / 空合并 / 字典，规则引擎应当能全部翻掉
        public List<string> SplitTags(string text)
        {
            return text.Split(',').Where(t => t.Length > 0).Select(t => t.Trim()).ToList();
        }

        public int SumScores(List<int> scores)
        {
            int total = 0;
            foreach (int s in scores)
            {
                total += s;
            }

            return total;
        }

        public int CountPositive(List<int> numbers)
        {
            int count = 0;
            foreach (var n in numbers)
            {
                if (n > 0)
                {
                    count++;
                }
            }

            return count;
        }

        public List<string> CleanTags(List<string> tags)
        {
            var result = new List<string>();
            foreach (var t in tags)
            {
                if (!string.IsNullOrWhiteSpace(t))
                {
                    result.Add(t.Trim());
                }
            }

            return result;
        }

        public string Grade(int score)
        {
            switch (score)
            {
                case 1:
                    return "一级";
                case 2:
                    return "二级";
                default:
                    return "其他";
            }
        }

        public string PickFirst(string a, string b)
        {
            string value = a ?? b;
            return value.ToUpper();
        }

        public int CountByKey(string key)
        {
            var map = new Dictionary<string, int>();
            map["a"] = 1;
            map["b"] = 2;
            if (map.ContainsKey(key))
            {
                return map[key];
            }

            return 0;
        }
    }
}