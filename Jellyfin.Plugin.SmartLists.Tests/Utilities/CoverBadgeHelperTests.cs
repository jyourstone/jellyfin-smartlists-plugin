using Jellyfin.Plugin.SmartLists.Utilities;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// The smart list badge is stamped into the top-left corner of generated covers, sized from the shorter edge, and a
/// badge failure must never cost the cover itself.
/// </summary>
public class CoverBadgeHelperTests
{
    [Fact]
    public void Badge_IsOnByDefault()
    {
        Assert.True(CoverBadgeHelper.IsEnabled);
    }

    /// <summary>
    /// On a 300x100 cover the badge is 14 px (14% of the shorter edge) at a 3 px inset: pixels change inside that
    /// square and nowhere else.
    /// </summary>
    [Fact]
    public void Badge_ChangesOnlyItsCornerSquare()
    {
        using var cover = Solid(300, 100);

        CoverBadgeHelper.ApplyBadge(cover, NullLogger.Instance);

        var badge = SKRectI.Create(3, 3, 14, 14);
        var changedInside = 0;
        for (var y = 0; y < cover.Height; y++)
        {
            for (var x = 0; x < cover.Width; x++)
            {
                var changed = cover.GetPixel(x, y) != Background;
                if (badge.Contains(x, y))
                {
                    changedInside += changed ? 1 : 0;
                }
                else
                {
                    Assert.False(changed, $"pixel ({x}, {y}) outside the badge changed");
                }
            }
        }

        Assert.True(changedInside > 0, "the badge drew nothing");
    }

    [Fact]
    public void Badge_OnATinyCover_DrawsWithoutFailing()
    {
        using var cover = Solid(1, 1);

        CoverBadgeHelper.ApplyBadge(cover, NullLogger.Instance);

        Assert.Equal(1, cover.Width);
    }

    [Fact]
    public void Badge_NeverThrows()
    {
        CoverBadgeHelper.ApplyBadge(null!, NullLogger.Instance);
    }

    private static readonly SKColor Background = new(10, 200, 30);

    private static SKBitmap Solid(int width, int height)
    {
        var bitmap = new SKBitmap(width, height);
        bitmap.Erase(Background);
        return bitmap;
    }
}
