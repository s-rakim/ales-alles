using System.Diagnostics;
using Alles.Core.Data;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Alles.App.Ui;

/// <summary>
/// A pill of clear glass. The rim bends whatever is behind the window, and while dictating the glass fills with
/// liquid whose surface moves with the speaker's voice.
/// </summary>
public sealed class LiquidGlass : Control
{
    public const double Shadow = 22;

    const string Shader = """
        uniform shader behind;
        uniform float2 size;     // whole control
        uniform float inset;     // room left for the shadow
        uniform float pixel;     // one physical pixel
        uniform float level;     // 0 empty, 1 full
        uniform float voice;     // 0 silent, 1 loud
        uniform float time;
        uniform float dark;      // 1 over dark content
        uniform float live;      // 0 when the screen cannot be read
        uniform float4 veilLight;
        uniform float4 veilDark;
        uniform float4 liquid;
        uniform float4 sunlit;   // liquid with light coming through it

        float edge(float2 p) {
            float2 half_ = size * .5 - inset;
            float r = half_.y;
            float2 q = abs(p - size * .5) - (half_ - r);
            return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - r;
        }

        half4 main(float2 p) {
            float d = edge(p);
            float cover = clamp(.5 - d / pixel, 0., 1.);
            if (cover <= 0.) return half4(0.);

            float2 n = float2(edge(p + float2(.5, 0.)) - edge(p - float2(.5, 0.)), edge(p + float2(0., .5)) - edge(p - float2(0., .5)));
            n = n / max(length(n), .0001);
            float h = size.y - 2. * inset;

            // Thick at the rim, flat in the middle, so only the rim bends light.
            float rim = clamp(1. + d / (h * .46), 0., 1.);
            float bend = rim * rim * rim;

            // Liquid surface: two slow swells, taller when someone is speaking.
            float x = p.x / h;
            float swell = (.5 + 4.2 * voice) * smoothstep(0., .25, level);
            float surface = inset + h * (1. - level * 1.04) + swell * (sin(x * 2.6 + time * 2.1) * .6 + sin(x * 4.7 - time * 3.3) * .4);
            float depth = p.y - surface;
            float wet = clamp(depth / pixel + .5, 0., 1.) * step(.002, level);

            // The rim is a strong lens: it squeezes a wide strip of the background into a narrow band.
            float2 shift = -n * bend * h * 1.05;
            shift += wet * float2(sin(p.y * .32 + time * 1.7), cos(p.x * .11 + time * 1.3)) * (1. + 2.4 * voice);
            half3 seen;
            seen.r = behind.eval(p + shift * .90).r;
            seen.g = behind.eval(p + shift).g;
            seen.b = behind.eval(p + shift * 1.10).b;
            half grey = dot(seen, half3(.299, .587, .114));
            seen = clamp(mix(half3(grey), seen, half(1.45)), 0., 1.);

            // Frosting sits behind the label and clears towards the rim.
            float frost = 1. - .88 * smoothstep(.45, .95, rim);
            half4 veil = half4(mix(veilLight, veilDark, dark));
            half3 glass = mix(seen, veil.rgb, mix(half(.86), veil.a * half(frost), half(live)));

            // Deep water in the middle, light passing through at the edges and just under the surface.
            float sunk = clamp(depth / h, 0., 1.);
            half3 deep = half3(liquid.rgb);
            half3 lit = half3(sunlit.rgb);
            float glow = .75 * pow(rim, 3.) * smoothstep(.35, 1., sunk) + .30 * exp(-sunk * 9.);
            half3 water = mix(seen, mix(deep, lit, half(clamp(glow, 0., 1.))), half(liquid.a) * half(mix(.72, 1., frost)));
            half3 color = mix(glass, water, half(wet));

            // The bright line where liquid meets glass.
            color += half3(.6) * half(exp(-depth * depth * .9) * smoothstep(.02, .3, level) * (1. - bend));

            // Light from the upper left: a crisp rim there, its exit glint opposite, and a soft inner glow.
            float2 light = normalize(float2(-.45, -.89));
            float facing = dot(n, light);
            float line = smoothstep(-1.7, -.5, d);
            float glint = line * (.95 * pow(max(facing, 0.), 1.4) + .65 * pow(max(-facing, 0.), 2.2) + .16);
            // A fine shade just inside the rim gives the glass an edge even over a white page.
            float shade = smoothstep(-7., -1.5, d) * (1. - line);
            color *= half(1. - shade * (.17 + .10 * max(-facing, 0.)) * (1. - .5 * dark));
            color += half3(glint) * half(mix(1., .8, dark));
            // A curved highlight along the top, like light on a wet pebble.
            float sheen = smoothstep(.30, .72, rim) * (1. - smoothstep(.72, .93, rim)) * pow(max(facing, 0.), 2.);
            color += half3(half(sheen * mix(.20, .13, dark)));
            return half4(clamp(color, 0., 1.) * half(cover), half(cover));
        }
        """;

    /// <summary>Frosting over light and dark content, then the liquid. The last number is strength.</summary>
    sealed record Palette(float[] VeilLight, float[] VeilDark, float[] Liquid, float[] Sunlit);

    static readonly Dictionary<Tint, Palette> Colors = new()
    {
        [Tint.Green] = new([.76f, .93f, .83f, .62f], [.035f, .15f, .09f, .58f], [.02f, .37f, .21f, .88f], [.25f, .85f, .50f, 1]),
        [Tint.Blue] = new([.76f, .88f, 1f, .64f], [.04f, .10f, .22f, .58f], [.03f, .28f, .64f, .88f], [.36f, .74f, 1f, 1]),
    };

    static readonly SKRuntimeEffect Program = SKRuntimeEffect.CreateShader(Shader, out var errors) ?? throw new InvalidOperationException(errors);
    static readonly long Epoch = Stopwatch.GetTimestamp();

    readonly Lock _gate = new();
    SKImage? _behind;

    /// <summary>How full the glass is, 0 to 1.</summary>
    public double Level { get; set; }
    public double Voice { get; set; }
    /// <summary>1 when the glass sits over dark content, 0 over light.</summary>
    public double Darkness { get; set; }
    public Tint Tint { get; set; }

    /// <summary>Hands over a picture of the screen behind this control. Null switches to frosted glass.</summary>
    public void SetBehind(SKImage? image)
    {
        lock (_gate)
        {
            _behind?.Dispose();
            _behind = image;
        }
    }

    public override void Render(DrawingContext context) =>
        context.Custom(new Drawing(this, new Rect(Bounds.Size), (float)Level, (float)Voice, (float)Darkness,
            (float)Stopwatch.GetElapsedTime(Epoch).TotalSeconds, (float)(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1)));

    sealed class Drawing(LiquidGlass owner, Rect bounds, float level, float voice, float dark, float time, float scaling) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Deflate(Shadow).Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            lock (owner._gate) owner.Draw(lease.SkCanvas, bounds.Size, level, voice, dark, time, scaling);
        }
    }

    void Draw(SKCanvas canvas, Size size, float level, float voice, float dark, float time, float scaling)
    {
        float w = (float)size.Width, h = (float)size.Height, inset = (float)Shadow;
        var pill = new SKRoundRect(new SKRect(inset, inset, w - inset, h - inset), (h - 2 * inset) / 2);

        // Shadow only outside the glass, or it would show through and muddy it.
        canvas.Save();
        canvas.ClipRoundRect(pill, SKClipOperation.Difference, true);
        foreach (var (drop, blur, alpha) in new[] { (7f, 9f, (byte)46), (1.5f, 2f, (byte)40) })
        {
            using var filter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur);
            using var shadow = new SKPaint { Color = new SKColor(6, 24, 20, alpha), MaskFilter = filter, IsAntialias = true };
            var cast = new SKRoundRect(pill);
            cast.Offset(0, drop);
            canvas.DrawRoundRect(cast, shadow);
        }
        canvas.Restore();

        using var fallback = SKShader.CreateColor(dark > .5 ? new SKColor(36, 48, 45) : new SKColor(238, 244, 242));
        using var screen = _behind?.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear),
            SKMatrix.CreateScale(w / _behind.Width, h / _behind.Height));
        // Not SKRuntimeShaderBuilder: disposing one also frees the compiled program it was given.
        var children = new SKRuntimeEffectChildren(Program) { ["behind"] = screen ?? fallback };
        using var uniforms = new SKRuntimeEffectUniforms(Program);
        uniforms["size"] = new[] { w, h };
        uniforms["inset"] = inset;
        uniforms["pixel"] = 1 / scaling;
        uniforms["level"] = level;
        uniforms["voice"] = voice;
        uniforms["time"] = time;
        uniforms["dark"] = dark;
        uniforms["live"] = screen is null ? 0f : 1f;
        var colors = Colors[Tint];
        uniforms["veilLight"] = colors.VeilLight;
        uniforms["veilDark"] = colors.VeilDark;
        uniforms["liquid"] = colors.Liquid;
        uniforms["sunlit"] = colors.Sunlit;
        using var shader = Program.ToShader(uniforms, children);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true };
        canvas.DrawRect(0, 0, w, h, paint);
    }
}
