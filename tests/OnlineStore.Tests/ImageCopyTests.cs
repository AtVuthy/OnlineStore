using Microsoft.AspNetCore.Hosting;
using NSubstitute;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Copying a picture, so a banner picture made from a product photo can be removed without touching the product photo.</summary>
public class ImageCopyTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "img-" + Guid.NewGuid().ToString("N"));
    public ImageCopyTests() => Directory.CreateDirectory(Path.Combine(root, "uploads", "products"));
    public void Dispose() => Directory.Delete(root, true);

    private LocalImageStorage Storage()
    {
        var env = Substitute.For<IWebHostEnvironment>(); env.WebRootPath.Returns(root);
        return new LocalImageStorage(env, new EnglishLocalizer());
    }

    [Fact]
    public void A_copy_is_a_separate_file_and_removing_it_keeps_the_original()
    {
        File.WriteAllText(Path.Combine(root, "uploads", "products", "a.png"), "x");
        var s = Storage();
        var copy = s.Copy("/uploads/products/a.png");
        Assert.NotNull(copy);
        Assert.NotEqual("/uploads/products/a.png", copy);
        Assert.True(File.Exists(Path.Combine(root, copy!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))));
        s.Delete(copy);
        Assert.True(File.Exists(Path.Combine(root, "uploads", "products", "a.png")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/uploads/products/missing.png")]
    [InlineData("/uploads/products/../../secret.txt")]
    [InlineData("/img/logo.png")]
    public void Nothing_is_copied_for_an_empty_missing_or_foreign_path(string? url) => Assert.Null(Storage().Copy(url));
}
