namespace OnlineStore.Helpers;

/// <summary>How the top menu bar behaves when the page is scrolled (Admin → Settings → Top menu bar).</summary>
public enum MenuBarMode
{
    /// <summary>Always visible at the top.</summary>
    Pinned = 0,
    /// <summary>Hides when scrolling down and comes back when scrolling up (more room to read on a phone).</summary>
    AutoHide = 1,
    /// <summary>Scrolls away with the page, as a normal page header.</summary>
    Normal = 2
}

/// <summary>Where the pinned behaviour applies. "Phones" means screens narrower than 992 px (phones and small tablets, where the menu is folded).</summary>
public enum MenuBarDevices
{
    All = 0,
    Phones = 1,
    Computers = 2
}

public static class MenuBar
{
    /// <summary>The CSS classes for the page's &lt;html&gt; element. Empty when the bar is not pinned.</summary>
    public static string HtmlClasses(MenuBarMode mode, MenuBarDevices devices)
    {
        if (mode == MenuBarMode.Normal) return "";
        var classes = new List<string> { "nav-pin", devices switch { MenuBarDevices.Phones => "nav-pin-phones", MenuBarDevices.Computers => "nav-pin-computers", _ => "nav-pin-all" } };
        if (mode == MenuBarMode.AutoHide) classes.Add("nav-autohide");
        return string.Join(' ', classes);
    }

    /// <summary>Safe conversion for values typed into a form or read from the database: anything unknown becomes the default.</summary>
    public static MenuBarMode ParseMode(string? text) => Enum.TryParse<MenuBarMode>(text, true, out var m) && Enum.IsDefined(m) ? m : MenuBarMode.Pinned;
    public static MenuBarDevices ParseDevices(string? text) => Enum.TryParse<MenuBarDevices>(text, true, out var d) && Enum.IsDefined(d) ? d : MenuBarDevices.All;
}
