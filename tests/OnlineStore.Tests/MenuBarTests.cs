using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using OnlineStore.Areas.Admin.Controllers;
using OnlineStore.Helpers;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>The top menu bar setting (Admin → Settings → Top menu bar).</summary>
public class MenuBarTests
{
    [Theory]
    [InlineData(MenuBarMode.Pinned, MenuBarDevices.All, "nav-pin nav-pin-all")]
    [InlineData(MenuBarMode.Pinned, MenuBarDevices.Phones, "nav-pin nav-pin-phones")]
    [InlineData(MenuBarMode.Pinned, MenuBarDevices.Computers, "nav-pin nav-pin-computers")]
    [InlineData(MenuBarMode.AutoHide, MenuBarDevices.All, "nav-pin nav-pin-all nav-autohide")]
    [InlineData(MenuBarMode.AutoHide, MenuBarDevices.Phones, "nav-pin nav-pin-phones nav-autohide")]
    [InlineData(MenuBarMode.Normal, MenuBarDevices.All, "")]
    [InlineData(MenuBarMode.Normal, MenuBarDevices.Phones, "")]
    public void The_page_gets_the_classes_that_match_the_setting(MenuBarMode mode, MenuBarDevices devices, string expected) =>
        Assert.Equal(expected, MenuBar.HtmlClasses(mode, devices));

    [Theory]
    [InlineData("Pinned", MenuBarMode.Pinned)]
    [InlineData("autohide", MenuBarMode.AutoHide)]
    [InlineData("Normal", MenuBarMode.Normal)]
    [InlineData("", MenuBarMode.Pinned)]
    [InlineData(null, MenuBarMode.Pinned)]
    [InlineData("Sticky", MenuBarMode.Pinned)]
    [InlineData("99", MenuBarMode.Pinned)]                   // a number outside the list is not a mode
    public void Anything_unknown_falls_back_to_pinned(string? text, MenuBarMode expected) => Assert.Equal(expected, MenuBar.ParseMode(text));

    [Theory]
    [InlineData("Phones", MenuBarDevices.Phones)]
    [InlineData("computers", MenuBarDevices.Computers)]
    [InlineData("All", MenuBarDevices.All)]
    [InlineData("tablet", MenuBarDevices.All)]
    [InlineData("7", MenuBarDevices.All)]
    [InlineData(null, MenuBarDevices.All)]
    public void Unknown_devices_fall_back_to_all_screens(string? text, MenuBarDevices expected) => Assert.Equal(expected, MenuBar.ParseDevices(text));

    [Fact]
    public async Task A_new_shop_starts_pinned_on_all_screens_and_the_choice_is_saved_and_read_back()
    {
        using var shop = new Shop();
        var settings = new MarketplaceSettings(shop.Db, new MemoryCache(new MemoryCacheOptions()));
        var first = await settings.GetAsync();
        Assert.Equal(MenuBarMode.Pinned, first.MenuBarMode);
        Assert.Equal(MenuBarDevices.All, first.MenuBarDevices);

        await settings.SaveAsync(s => { s.MenuBarMode = MenuBarMode.AutoHide; s.MenuBarDevices = MenuBarDevices.Phones; });
        var after = await settings.GetAsync();                      // saving clears the one-minute cache
        Assert.Equal(MenuBarMode.AutoHide, after.MenuBarMode);
        Assert.Equal(MenuBarDevices.Phones, after.MenuBarDevices);
    }

    [Fact]
    public async Task The_admin_form_saves_the_choice_and_ignores_made_up_values()
    {
        using var shop = new Shop();
        var settings = new MarketplaceSettings(shop.Db, new MemoryCache(new MemoryCacheOptions()));
        var controller = new SettingsController(shop.Db, settings, Substitute.For<IGuideService>(), shop.L)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), Substitute.For<ITempDataProvider>())
        };

        await controller.SaveMenuBar("Normal", "Computers");
        var saved = await settings.GetAsync();
        Assert.Equal(MenuBarMode.Normal, saved.MenuBarMode);
        Assert.Equal(MenuBarDevices.Computers, saved.MenuBarDevices);
        Assert.NotNull(controller.TempData["Success"]);

        await controller.SaveMenuBar("<script>", "99");               // nothing breaks; the defaults apply
        var fallback = await settings.GetAsync();
        Assert.Equal(MenuBarMode.Pinned, fallback.MenuBarMode);
        Assert.Equal(MenuBarDevices.All, fallback.MenuBarDevices);
    }

    [Fact]
    public void Only_full_admins_can_change_it()
    {
        var authorize = typeof(SettingsController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ToList();
        Assert.Contains(authorize, a => a.Roles == OnlineStore.Models.Roles.Admin);
        Assert.Contains(authorize, a => a.Policy == OnlineStore.Models.StaffPolicies.FullAdmin);
    }
}
