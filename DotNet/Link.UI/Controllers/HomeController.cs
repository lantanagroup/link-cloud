using Link.UI.Services;
using Microsoft.AspNetCore.Mvc;

namespace Link.UI.Controllers;

public sealed class HomeController : Controller
{
    private readonly IHomeOverview _overview;

    public HomeController(IHomeOverview overview)
    {
        _overview = overview;
    }

    public IActionResult Index()
    {
        ViewData["Title"] = "Dashboard";
        return View();
    }

    /// <summary>
    /// Admin.BFF login sets RedirectUri to {origin}/dashboard. Land on the dashboard,
    /// or on the local return path stored before the challenge. That path is read once.
    /// The landing is a page, not a redirect, and needs no session: see SignInRules.IsLanding.
    /// </summary>
    [HttpGet("/dashboard")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Dashboard()
    {
        var target = SignInRules.TakeReturn(Request, Response);
        if (string.IsNullOrEmpty(target))
            target = "/";

        return Content(SignInRules.LandingHtml(target), "text/html; charset=utf-8");
    }

    /// <summary>HTML fragment the home region swaps in. The shell paints before this runs.</summary>
    [HttpGet("/Home/overview")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Overview(CancellationToken cancellationToken)
    {
        return PartialView("_Overview", await _overview.LoadAsync(cancellationToken));
    }

    /// <summary>Same cards as <see cref="Overview"/>, as JSON. Same sign-in as the rest of the shell.</summary>
    [HttpGet("/Home/overview/data")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> OverviewData(CancellationToken cancellationToken)
    {
        return Json(await _overview.LoadAsync(cancellationToken));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        ViewData["Title"] = "Error";
        return View();
    }

    [HttpGet("/Home/NotFound")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult NotFoundPage()
    {
        Response.StatusCode = StatusCodes.Status404NotFound;
        ViewData["Title"] = "Page not found";
        return View("NotFound");
    }
}
