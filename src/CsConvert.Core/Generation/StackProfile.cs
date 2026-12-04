using System;
using System.Collections.Generic;
using System.Linq;

namespace CsConvert.Generation
{
    /// <summary>
    /// 目标栈预设。选一次，生成器的依赖版本、语法级别、前端框架全部跟着变。
    /// </summary>
    public class StackProfile
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string SpringBootVersion { get; set; }
        public string JavaVersion { get; set; }
        public string MyBatisPlusVersion { get; set; }
        public string Frontend { get; set; }
        public string Description { get; set; }

        public static readonly StackProfile Java8 = new StackProfile
        {
            Key = "java8",
            Name = "Spring Boot 2.7 + Java 8 + MyBatis-Plus + Vue3",
            SpringBootVersion = "2.7.18",
            JavaVersion = "1.8",
            MyBatisPlusVersion = "3.5.5",
            Frontend = "vue3-element-plus",
            Description = "信创/老环境首选，JDK8 可编译，本机即可验证"
        };

        public static readonly StackProfile Java17 = new StackProfile
        {
            Key = "java17",
            Name = "Spring Boot 3.2 + Java 17 + MyBatis-Plus + Vue3",
            SpringBootVersion = "3.2.5",
            JavaVersion = "17",
            MyBatisPlusVersion = "3.5.5",
            Frontend = "vue3-element-plus",
            Description = "新项目首选，需要 JDK17 运行时"
        };

        public static IEnumerable<StackProfile> All
        {
            get { yield return Java8; yield return Java17; }
        }

        public static StackProfile Resolve(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return Java8;
            StackProfile p = All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            return p ?? Java8;
        }
    }
}