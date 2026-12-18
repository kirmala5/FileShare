using Microsoft.AspNetCore.Mvc;

namespace FileShare.Api.Controllers;

/// <summary>Razor-страницы Web-интерфейса. Данные страницы получают через REST API (JWT в localStorage).</summary>
[ApiExplorerSettings(IgnoreApi = true)]
public class PagesController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => Redirect("/files");

    [HttpGet("/register")]
    public IActionResult Register() => View();

    [HttpGet("/login")]
    public IActionResult Login() => View();

    [HttpGet("/files")]
    public IActionResult Files() => View();

    [HttpGet("/files/upload")]
    public IActionResult Upload() => View();

    [HttpGet("/files/{id:guid}")]
    public IActionResult Details(Guid id)
    {
        ViewData["Id"] = id;
        return View();
    }

    [HttpGet("/share/{token}")]
    public IActionResult Share(string token)
    {
        ViewData["Token"] = token;
        return View();
    }

    [HttpGet("/admin")]
    public IActionResult Admin() => View();
}
