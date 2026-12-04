using System.Net;
using System.Net.Http.Json;
using Shared.Contracts;
using Web.Components.Features.Account;
using Web.Components.Features.Sidebar;

namespace Web.Tests;

public sealed class SidebarAndAccountComponentTests : WorkspaceComponentTest
{
    [Test]
    public async Task SidebarAccountMenuSignsOut()
    {
        await SignInAsync();
        var cut = Render<WorkspaceSidebar>();

        var toggle = cut.Find(".profile-menu-toggle");
        Assert.That(toggle.GetAttribute("aria-expanded"), Is.EqualTo("false"));
        toggle.Click();
        Assert.That(cut.Find(".profile-menu-toggle").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(cut.Find(".profile-menu a").GetAttribute("href"), Is.EqualTo("settings"));
        cut.Find(".profile-menu button").Click();

        Assert.That(AuthModule.Invocations.Any(call => call.Identifier == "logout"), Is.True);
        Assert.That(Auth.Session.SignedIn, Is.False);
    }

    [Test]
    public async Task UpgradeCardLinksToPricing()
    {
        await SignInAsync();
        Api.Respond = (request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/billing/prices" => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(Array.Empty<BillingPrice>())
            },
            "/api/v1/billing" => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new BillingSummary("Free", "none", false, null, 0, 10))
            },
            _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        });
        await Billing.InitialiseAsync();
        var cut = Render<UpgradeCard>();
        Assert.That(cut.Markup, Does.Contain("Make room for more"));
        Assert.That(cut.Find("a").GetAttribute("href"), Is.EqualTo("pricing"));
    }

    [Test]
    public async Task UpgradeCardIsHiddenForAnEntitledProCustomer()
    {
        await SignInAsync();
        Api.Respond = (request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/billing/prices" => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(Array.Empty<BillingPrice>())
            },
            "/api/v1/billing" => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new BillingSummary("Pro", "active", false, DateTimeOffset.UtcNow.AddDays(25), 0, 100))
            },
            _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        });
        await Billing.InitialiseAsync();

        var cut = Render<UpgradeCard>();

        Assert.That(cut.FindAll(".upgrade-card"), Is.Empty);
    }

    [Test]
    public async Task WorkspaceSidebarShowsActiveViewAndLivePlannedCount()
    {
        var cut = Render<WorkspaceSidebar>(p => p.Add(c => c.View, "projects"));
        Assert.That(cut.Find(".side-link.active").GetAttribute("aria-label"), Is.EqualTo("Projects"));
        Assert.That(cut.Find(".side-link.active").GetAttribute("aria-current"), Is.EqualTo("page"));
        Assert.That(cut.Find(".assistant-link").GetAttribute("href"), Is.EqualTo("settings#integrations"));
        Assert.That(cut.Find(".assistant-link").GetAttribute("aria-label"), Is.EqualTo("Connect your AI assistant"));
        Assert.That(Content(cut.Find(".nav-count")), Is.EqualTo("1"));
        PlannedTask.IsComplete = true;
        await cut.InvokeAsync(Store.SaveAsync);
        cut.WaitForState(() => cut.FindAll(".nav-count").Count == 0);
        PlannedTask.IsComplete = false;
        PlannedTask.PlannedToday = false;
        await cut.InvokeAsync(Store.SaveAsync);
        cut.WaitForState(() => cut.FindAll(".nav-count").Count == 0);
        Assert.That(cut.FindAll(".nav-count"), Is.Empty);
        Assert.That(cut.Find(".profile-link").GetAttribute("href"), Is.EqualTo("settings"));
        Assert.That(Content(cut.Find(".brand")), Does.Contain("flowmate.ai"));
    }

    [Test]
    public void WorkspaceTopbarShowsTitleAndAccountAndTogglesTheme()
    {
        var cut = Render<WorkspaceTopbar>(p => p.Add(c => c.Title, "Reports"));
        Assert.That(Content(cut.Find(".crumb strong")), Is.EqualTo("Reports"));
        Assert.That(Content(cut.Find(".user-chip")), Is.EqualTo("AM"));
        cut.Find(".icon-button").Click();
        Assert.That(cut.Find(".icon-button").GetAttribute("aria-label"), Is.EqualTo("Switch to light mode"));
        cut.Find(".user-chip").Click();
        Assert.That(Navigation.Uri, Does.EndWith("/settings"));
    }

    [Test]
    public void WorkspaceTopbarShowsSignInForAConfiguredSignedOutUser()
    {
        Configuration["Auth0:Domain"] = "auth.example.test";
        Configuration["Auth0:ClientId"] = "client";
        Configuration["Auth0:Audience"] = "api";
        var cut = Render<WorkspaceTopbar>();
        Assert.That(cut.FindAll(".user-chip"), Is.Empty);
        Assert.That(Content(cut.Find(".quiet-button")), Is.EqualTo("Sign in"));
        cut.Find(".quiet-button").Click();
        Assert.That(Navigation.Uri, Does.EndWith("/settings"));
    }

    [Test]
    public void WorkspaceSignInOffersOnlyTheConfiguredGoogleProvider()
    {
        var cut = Render<WorkspaceSignIn>();
        Assert.That(cut.FindAll(".auth-provider").Count, Is.EqualTo(1));
        Assert.That(Content(cut.Find(".auth-provider")), Is.EqualTo("Continue with Google"));
        cut.Find(".auth-provider").Click();
        var invocation = AuthModule.Invocations.Where(call => call.Identifier == "login").Single();
        Assert.That(invocation.Arguments[1], Is.EqualTo("google-oauth2"));
    }
}
