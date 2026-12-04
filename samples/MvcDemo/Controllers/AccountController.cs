using System;
using System.Collections.Generic;
using System.Web.Mvc;

namespace MvcDemo.Controllers
{
    public class AccountController : Controller
    {
        private static readonly List<Account> Accounts = new List<Account>
        {
            new Account { Id = 1, UserName = "admin", RealName = "管理员", Enabled = true },
            new Account { Id = 2, UserName = "zhangsan", RealName = "张三", Enabled = false }
        };

        [HttpGet]
        public ActionResult Login()
        {
            ViewBag.Title = "用户登录";
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Login(string userName, string password)
        {
            ViewBag.Title = "用户登录";
            if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "用户名和密码不能为空";
                return View();
            }

            if (password != "123456")
            {
                ViewBag.Error = "密码错误";
                return View();
            }

            return RedirectToAction("List");
        }

        public ActionResult List(string keyword)
        {
            ViewBag.Title = "账号列表";
            ViewBag.Keyword = keyword;
            return View(Accounts);
        }

        [HttpPost]
        public JsonResult Query(string keyword)
        {
            var result = Accounts.FindAll(a => string.IsNullOrEmpty(keyword) || a.UserName.Contains(keyword));
            return Json(new { total = result.Count, rows = result });
        }

        public ActionResult Logout()
        {
            return RedirectToAction("Login");
        }
    }

    public class Account
    {
        public int Id { get; set; }
        public string UserName { get; set; }
        public string RealName { get; set; }
        public bool Enabled { get; set; }
    }
}