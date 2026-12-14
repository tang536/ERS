using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using SkiaSharp;

// 滑块验证码：服务端生成背景图与缺口位置，校验偏移后签发一次性票据（120 秒有效）。
namespace ERental.Services;

public sealed class SliderCaptchaService(IMemoryCache cache)
{
    public const int ExpiresInSeconds = 120;

    public const int TicketExpiresInSeconds = 300;

    public const int Width = 340;
    public const int Height = 190;
    public const int PieceSize = 48;

    private const int Bump = 9;

    public const int PieceCanvas = PieceSize + (Bump * 2);

    private const int Tolerance = 7;

    private const string ChallengePrefix = "auth:slider:";
    private const string TicketPrefix = "auth:slider-ticket:";

    public SliderChallenge Create(string? clientIp)
    {
        var id = Guid.NewGuid().ToString("N");
        var targetX = RandomNumberGenerator.GetInt32(Bump + 16, Width - PieceCanvas - 12);
        var targetY = RandomNumberGenerator.GetInt32(12, Height - PieceCanvas - 12);

        using var background = RenderBackground();
        using var piece = RenderPiece(background, targetX, targetY);
        using var holed = RenderHole(background, targetX + Bump, targetY + Bump);

        cache.Set(ChallengePrefix + id, new Entry(targetX, NormalizeIp(clientIp)), TimeSpan.FromSeconds(ExpiresInSeconds));

        return new SliderChallenge(
            id,
            ToDataUrl(holed),
            ToDataUrl(piece),
            Width,
            Height,
            PieceCanvas,
            targetY,
            Width - PieceCanvas,
            ExpiresInSeconds);
    }

    public string? Verify(string? id, int offset, string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        var key = ChallengePrefix + id.Trim();
        Entry? entry;
        try
        {
            entry = cache.Get<Entry>(key);
        }
        catch (Exception)
        {
            return null;
        }
        cache.Remove(key);
        if (entry is null) return null;
        if (!string.Equals(entry.Ip, NormalizeIp(clientIp), StringComparison.Ordinal)) return null;
        if (Math.Abs(offset - entry.TargetX) > Tolerance) return null;

        var ticket = Guid.NewGuid().ToString("N");
        cache.Set(TicketPrefix + ticket, new TicketEntry(entry.Ip), TimeSpan.FromSeconds(TicketExpiresInSeconds));
        return ticket;
    }

    public bool ConsumeTicket(string? ticket, string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(ticket)) return false;
        var key = TicketPrefix + ticket.Trim();
        TicketEntry? entry;
        try
        {
            entry = cache.Get<TicketEntry>(key);
        }
        catch (Exception)
        {
            return false;
        }
        cache.Remove(key);
        return entry is not null
            && string.Equals(entry.Ip, NormalizeIp(clientIp), StringComparison.Ordinal);
    }

    public int? Peek(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return cache.Get<Entry>(ChallengePrefix + id.Trim())?.TargetX;
    }

    private static string NormalizeIp(string? ip) => string.IsNullOrWhiteSpace(ip) ? "unknown" : ip.Trim();

    private static string ToDataUrl(SKImage image)
    {
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return $"data:image/png;base64,{Convert.ToBase64String(data.ToArray())}";
    }

    private static SKImage RenderBackground()
    {
        var rnd = new Random(RandomNumberGenerator.GetInt32(int.MaxValue));
        var palette = PickPalette(rnd);
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(Width, Height),
                [palette.Base, palette.Mid, palette.Light],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, Width, Height, paint);
        }

        for (var i = 0; i < 7; i++)
        {
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Color = palette.Accent.WithAlpha((byte)rnd.Next(28, 76))
            };
            var r = rnd.Next(24, 80);
            canvas.DrawCircle(rnd.Next(0, Width), rnd.Next(0, Height), r, paint);
        }

        using (var paint = new SKPaint { IsAntialias = true })
        {
            for (var i = 0; i < 6; i++)
            {
                paint.Color = (i % 2 == 0 ? SKColors.White : palette.Accent).WithAlpha((byte)rnd.Next(40, 105));
                paint.StrokeWidth = rnd.Next(1, 5);
                using var path = new SKPath();
                path.MoveTo(rnd.Next(-20, 40), rnd.Next(0, Height));
                path.CubicTo(
                    rnd.Next(60, 130), rnd.Next(-30, Height + 30),
                    rnd.Next(180, 270), rnd.Next(-30, Height + 30),
                    Width + 20, rnd.Next(0, Height));
                canvas.DrawPath(path, paint);
            }
        }

        using (var paint = new SKPaint { IsAntialias = true })
        {
            for (var i = 0; i < 90; i++)
            {
                paint.Color = (i % 3 == 0 ? SKColors.White : palette.Light).WithAlpha((byte)rnd.Next(25, 95));
                canvas.DrawCircle(rnd.Next(0, Width), rnd.Next(0, Height), rnd.Next(1, 3), paint);
            }
        }

        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateRadialGradient(
                new SKPoint(Width * .5f, Height * .45f),
                Width * .72f,
                [SKColors.Transparent, new SKColor(0, 0, 0, 58)],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, Width, Height, paint);
        }

        return surface.Snapshot();
    }

    private static SKImage RenderPiece(SKImage background, int targetX, int targetY)
    {
        using var surface = SKSurface.Create(new SKImageInfo(PieceCanvas, PieceCanvas, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        using var path = BuildJigsawPath(Bump, Bump, PieceSize, Bump);
        canvas.Save();
        canvas.ClipPath(path, antialias: true);
        canvas.DrawImage(background, -targetX, -targetY);
        canvas.Restore();

        using (var shadow = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 5,
            Color = new SKColor(0, 0, 0, 70)
        })
            canvas.DrawPath(path, shadow);

        using (var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(255, 255, 255, 190)
        })
            canvas.DrawPath(path, border);

        return surface.Snapshot();
    }

    private static SKImage RenderHole(SKImage background, int holeX, int holeY)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.DrawImage(background, 0, 0);

        using var path = BuildJigsawPath(holeX, holeY, PieceSize, Bump);

        using (var fill = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0, 0, 0, 92)
        })
            canvas.DrawPath(path, fill);

        using (var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.6f,
            Color = new SKColor(255, 255, 255, 125)
        })
            canvas.DrawPath(path, border);

        return surface.Snapshot();
    }

    private static SKPath BuildJigsawPath(float x, float y, float size, float bump)
    {
        var path = new SKPath();
        path.MoveTo(x, y);
        path.LineTo(x + (size * .34f), y);
        path.CubicTo(
            x + (size * .34f), y - bump,
            x + (size * .66f), y - bump,
            x + (size * .66f), y);
        path.LineTo(x + size, y);
        path.LineTo(x + size, y + (size * .34f));
        path.CubicTo(
            x + size + bump, y + (size * .34f),
            x + size + bump, y + (size * .66f),
            x + size, y + (size * .66f));
        path.LineTo(x + size, y + size);
        path.LineTo(x + (size * .66f), y + size);
        path.CubicTo(
            x + (size * .66f), y + size + bump,
            x + (size * .34f), y + size + bump,
            x + (size * .34f), y + size);
        path.LineTo(x, y + size);
        path.LineTo(x, y + (size * .66f));
        path.CubicTo(
            x - bump, y + (size * .66f),
            x - bump, y + (size * .34f),
            x, y + (size * .34f));
        path.LineTo(x, y);
        path.Close();
        return path;
    }

    private static (SKColor Base, SKColor Mid, SKColor Light, SKColor Accent) PickPalette(Random rnd)
    {
        var palettes = new[]
        {
            (new SKColor(0x16, 0x2A, 0x4A), new SKColor(0x1E, 0x5C, 0x8A), new SKColor(0x5A, 0xC8, 0xD8), new SKColor(0xF2, 0xB0, 0x5E)),
            (new SKColor(0x3B, 0x1D, 0x2E), new SKColor(0x7A, 0x2E, 0x4C), new SKColor(0xD9, 0x6C, 0x8F), new SKColor(0xF3, 0xC9, 0x7A)),
            (new SKColor(0x13, 0x2E, 0x28), new SKColor(0x2C, 0x6B, 0x4F), new SKColor(0x8B, 0xC9, 0x7A), new SKColor(0xF0, 0xD3, 0x7C)),
            (new SKColor(0x2B, 0x21, 0x4A), new SKColor(0x52, 0x3D, 0x8C), new SKColor(0x9B, 0x7D, 0xD8), new SKColor(0xF0, 0x9F, 0xB8)),
            (new SKColor(0x2D, 0x24, 0x1B), new SKColor(0x6E, 0x4E, 0x2D), new SKColor(0xC9, 0x9A, 0x5E), new SKColor(0xE8, 0x7A, 0x5C)),
            (new SKColor(0x17, 0x2B, 0x33), new SKColor(0x2F, 0x5D, 0x6B), new SKColor(0x77, 0xB8, 0xB0), new SKColor(0xF2, 0x8C, 0x6B)),
        };
        return palettes[rnd.Next(0, palettes.Length)];
    }

    private sealed record Entry(int TargetX, string Ip);
    private sealed record TicketEntry(string Ip);
}

public sealed record SliderChallenge(
    string Id,
    string BackgroundDataUrl,
    string PieceDataUrl,
    int Width,
    int Height,
    int PieceCanvas,
    int PieceY,
    int MaxOffset,
    int ExpiresInSeconds);
