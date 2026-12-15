using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Localization;

namespace OnlineStore.Localization;

/// <summary>Marker type for the app's single shared set of translations.</summary>
public class SharedResource;

/// <summary>
/// Translations live in Resources/{culture}.json as "English text": "translation" pairs.
/// English is the key, so a missing translation falls back to readable English.
/// </summary>
public class JsonStringLocalizerFactory(IWebHostEnvironment env, ILogger<JsonStringLocalizerFactory> logger) : IStringLocalizerFactory
{
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> cache = new();
    private readonly ConcurrentDictionary<string, byte> reportedMissing = new();

    public IStringLocalizer Create(Type resourceSource) => new JsonStringLocalizer(this);
    public IStringLocalizer Create(string baseName, string location) => new JsonStringLocalizer(this);

    internal string? Find(string key, CultureInfo culture)
    {
        for (var c = culture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            if (c.TwoLetterISOLanguageName == "en") return null;
            var table = cache.GetOrAdd(c.Name, Load);
            if (table.TryGetValue(key, out var value)) return value;
        }
        if (culture.TwoLetterISOLanguageName != "en" && reportedMissing.TryAdd(culture.Name + "|" + key, 0))
            logger.LogWarning("Missing translation [{Culture}]: {Key}", culture.Name, key);
        return null;
    }

    internal IEnumerable<string> Keys(CultureInfo culture) => cache.GetOrAdd(culture.Name, Load).Keys;

    private IReadOnlyDictionary<string, string> Load(string culture)
    {
        var path = Path.Combine(env.ContentRootPath, "Resources", culture + ".json");
        if (!File.Exists(path)) return new Dictionary<string, string>();
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
    }
}

public class JsonStringLocalizer(JsonStringLocalizerFactory factory) : IStringLocalizer
{
    public LocalizedString this[string name]
    {
        get
        {
            var value = factory.Find(name, CultureInfo.CurrentUICulture);
            return new LocalizedString(name, value ?? name, resourceNotFound: value is null);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var format = this[name];
            return new LocalizedString(name, string.Format(CultureInfo.CurrentCulture, format.Value, arguments), format.ResourceNotFound);
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        factory.Keys(CultureInfo.CurrentUICulture).Select(k => this[k]);
}
