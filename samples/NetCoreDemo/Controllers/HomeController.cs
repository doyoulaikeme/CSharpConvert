using Microsoft.AspNetCore.Mvc;

namespace NetCoreDemo.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        ViewData["Title"] = "工作台";
        return View();
    }

    public IActionResult About()
    {
        ViewData["Title"] = "关于系统";
        return View();
    }
}