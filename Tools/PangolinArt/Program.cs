// Tools/PangolinArt: draws the 月河穿山甲 (Moon River pangolin, MonsterImage.Yuehe06). The fork's databases spawn it in 月河村, but
// no client ever had its art: the fork pointed it at Mon-31 shape 6, which is empty in every Mon-31.Zl (decision #28, P2-14).
//
// The animal is modelled in 3D: a scaled body and tail (overlapping keratin scales, pale skin on the belly), a small cone-shaped
// head, four short legs, long curved claws on the front feet. It is posed for each animation of FrameSet.DefaultMonster (stand
// and breathe, walk, rear up and slash, flinch, curl into a ball and die), rendered with the game's camera (a cell is 48x32
// pixels: the ground is seen from asin(2/3), about 42 degrees) from the game's 8 directions, and written as Mon-31 shape 6
// (images 6000-6329) into a fork library. The client draws the Mon-31 images that the official Mon-31.Zl lacks from
// ForkMon-31.Zl next to it (MirLibrary.Fallback), so the monster keeps the fork's own Mon-31 shape 6.
//
//   dotnet run --project Tools/PangolinArt -- <client>\Data\ForkMon-31.Zl [preview folder]
//
// No outside picture is used: every pixel comes from this program. See docs/FORK_ASSETS_zh.md.
using System.IO.Compression;
using System.Numerics;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;

if (args.Length < 1) { Console.Error.WriteLine("usage: PangolinArt <ForkMon-31.Zl> [preview folder]"); return 2; }

var images = new SortedDictionary<int, Sprite>();
foreach (var (name, start, frames) in Pangolin.Animations)
    for (int dir = 0; dir < 8; dir++)
        for (int f = 0; f < frames; f++)
            images[Pangolin.Shape * 1000 + start + dir * 10 + f] = Renderer.Render(Pangolin.Build(Pose.For(name, f)), dir);

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
ZlWriter.Write(args[0], images);
Console.WriteLine($"{args[0]}: {images.Count} images (Mon-31 shape {Pangolin.Shape}, {images.Keys.First()}-{images.Keys.Last()}), {new FileInfo(args[0]).Length / 1024} KB");

if (args.Length > 1) Preview.Write(args[1], images);
return 0;

/// <summary>A drawn frame: RGBA pixels and where the image sits relative to the cell (as the game's OffSetX / OffSetY).</summary>
sealed class Sprite
{
    public int Width, Height, OffSetX, OffSetY;
    public byte[] Rgba;
}

/// <summary>A sphere of the model; the body, tail, head and legs are chains of them.</summary>
struct Ball
{
    public Vector3 C;          // centre, model space: x forward (to the head), y to the left, z up; units are screen pixels
    public float R;
    public Part Part;
    public float A, Rad;       // along the spine: arc length from the tail tip (0) to the snout (100), and the body radius there
    public Vector3 T, N, B;    // spine frame: tangent (to the head), back (dorsal), left
}

enum Part : byte { Body, Skin, Leg, Claw, Eye }

/// <summary>The animation state of one frame.</summary>
sealed class Pose
{
    public float Breath = 1, TailSway, Gait = float.NaN, Rear, HeadLift, Forward, Curl, Bob, Reach;

    static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    public static Pose For(string animation, int f)
    {
        var p = new Pose();
        switch (animation)
        {
            case "Standing": // 4 frames: breathing, the tail tip moving a little
            {
                float t = f / 4f * MathF.Tau, b = MathF.Sin(t);
                p.Breath = 1 + 0.03f * b; p.TailSway = 0.10f * MathF.Sin(t + 1); p.HeadLift = 0.06f * b;
                break;
            }
            case "Walking": // 6 frames: diagonal legs together, the tail swinging
            {
                float t = f / 6f * MathF.Tau;
                p.Gait = t; p.TailSway = 0.22f * MathF.Sin(t); p.Bob = 0.8f * MathF.Cos(2 * t);
                break;
            }
            case "Combat1": // 6 frames: rear up on the hind legs, slash down with the front claws, recover
                (p.Rear, p.Reach, p.Forward, p.HeadLift) = f switch
                {
                    0 => (0.08f, 0.2f, -1f, 0.05f),
                    1 => (0.50f, 0.8f, -1.5f, 0.10f),
                    2 => (0.85f, 1f, -1f, 0.15f),
                    3 => (0.02f, 1f, 7f, -0.15f),
                    4 => (-0.04f, 0.5f, 6f, -0.10f),
                    _ => (0f, 0.1f, 2f, 0f),
                };
                break;
            case "Struck": // 2 frames: flinch back, head up
                p.Forward = f == 0 ? -3.5f : -1.5f; p.HeadLift = f == 0 ? 0.35f : 0.15f; p.Rear = f == 0 ? 0.08f : 0.03f; p.TailSway = 0.15f;
                break;
            case "Die": // 10 frames: flinch, then roll up into a ball (as pangolins do); the last frame is FrameSet's Dead frame
                p.Curl = Smooth(f / 7f);
                p.HeadLift = f == 0 ? 0.3f : f == 1 ? 0.15f : 0;
                break;
        }
        return p;
    }
}

static class Pangolin
{
    public const int Shape = 6;
    /// <summary>FrameSet.DefaultMonster: first index and frame count of each animation; each direction adds 10.</summary>
    public static readonly (string Name, int Start, int Frames)[] Animations =
        { ("Standing", 0, 4), ("Walking", 80, 6), ("Combat1", 160, 6), ("Struck", 240, 2), ("Die", 320, 10) };

    const float Step = 0.25f, Length = 100;

    static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Body radius along the spine: tapering tail, round body, thin neck, cone-shaped head.</summary>
    public static float Radius(float a)
    {
        if (a < 42) return 2.2f + 8.3f * MathF.Pow(a / 42, 0.9f);
        if (a < 78) return 10.5f + 0.5f * (a - 42) / 36 + 2.4f * MathF.Sin(MathF.PI * (a - 42) / 36);
        if (a < 84) return 11f - 4f * Smooth((a - 78) / 6);
        return MathF.Max(1.6f, 7f * MathF.Pow(1 - (a - 84) / 16, 0.8f));
    }

    /// <summary>Scale rows: u counts rows from the tail tip; rows are shorter where the body is thin.</summary>
    static readonly float[] URows = BuildRows();
    static float[] BuildRows()
    {
        int n = (int)(Length / Step) + 1;
        var u = new float[n];
        for (int i = 1; i < n; i++) u[i] = u[i - 1] + Step / RowLength((i - 0.5f) * Step);
        return u;
    }
    public static float RowLength(float a) => 3.0f + 0.3f * Radius(a);
    public static float Rows(float a) => URows[Math.Clamp((int)MathF.Round(a / Step), 0, URows.Length - 1)];

    public static List<Ball> Build(Pose pose)
    {
        int n = (int)(Length / Step) + 1;
        var pos = new Vector3[n];
        var t = new Vector3[n];
        var up = new Vector3[n];
        var rad = new float[n];
        float curlTurn = MathF.Tau * 1.2f; // a little over one turn: the tail wraps over the tucked-in head
        for (int i = 0; i < n; i++)
        {
            float a = i * Step;
            float pitch = (a < 42 ? 0.55f * MathF.Sin(MathF.PI * a / 42) + 0.1f * Smooth((a - 30) / 12) : a < 78 ? 0.10f * MathF.Cos(MathF.PI * (a - 42) / 36) : 0)
                          - 0.42f * Smooth((a - 76) / 8)
                          + pose.Rear * Smooth((a - 40) / 6) - 0.6f * pose.Rear * Smooth((a - 78) / 5)
                          + pose.HeadLift * Smooth((a - 80) / 4);
            // Curled: the spine turns towards the belly all along, the back on top (the middle of the body is level).
            pitch = pitch + (curlTurn * (0.55f - a / Length) - pitch) * pose.Curl;
            float yaw = (a < 42 ? pose.TailSway * (1 - a / 42) * (1 - a / 42) : 0) * (1 - pose.Curl);
            t[i] = new Vector3(MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch));
            up[i] = new Vector3(-MathF.Sin(pitch) * MathF.Cos(yaw), -MathF.Sin(pitch) * MathF.Sin(yaw), MathF.Cos(pitch));
            rad[i] = Radius(a) * (a > 42 && a < 84 ? pose.Breath : 1);
            if (i > 0) pos[i] = pos[i - 1] + (t[i - 1] + t[i]) * (Step / 2);
        }

        // Standing: the middle of the body clears the ground by 5; curled: the ball rests on the ground, centred.
        int mid = (int)(60 / Step);
        Vector3 stand = new Vector3(0, 0, rad[mid] + 5 + pose.Bob) - pos[mid];
        Vector3 centre = Vector3.Zero; float low = float.MaxValue;
        for (int i = 0; i < n; i++) { centre += pos[i]; low = MathF.Min(low, pos[i].Z - rad[i]); }
        centre /= n;
        Vector3 ball = new Vector3(-centre.X, -centre.Y, -low);
        Vector3 shift = Vector3.Lerp(stand, ball, pose.Curl) + new Vector3(pose.Forward, 0, 0);

        var balls = new List<Ball>();
        for (int i = 0; i < n; i++)
        {
            float a = i * Step;
            balls.Add(new Ball { C = pos[i] + shift, R = rad[i], Part = a > 86 ? Part.Skin : Part.Body, A = a, Rad = rad[i], T = t[i], N = up[i], B = Vector3.Cross(up[i], t[i]) });
        }
        Ball At(float a) => balls[(int)MathF.Round(a / Step)];

        // Eyes and small ears.
        foreach (int side in new[] { 1, -1 })
        {
            Ball h = At(91);
            balls.Add(new Ball { C = h.C + h.B * (side * 0.82f * h.Rad) + h.N * (0.42f * h.Rad), R = 1.4f, Part = Part.Eye, A = 91, Rad = h.Rad, T = h.T, N = h.N, B = h.B });
            Ball e = At(86);
            balls.Add(new Ball { C = e.C + e.B * (side * 0.78f * e.Rad) + e.N * (0.45f * e.Rad), R = 1.6f, Part = Part.Skin, A = 86, Rad = e.Rad, T = e.T, N = e.N, B = e.B });
        }

        // Legs: hind at 48, front at 74; a leg is a bent chain from the body to the foot, then the claws.
        foreach (bool front in new[] { false, true })
            foreach (int side in new[] { 1, -1 })
                Leg(balls, At(front ? 74 : 48), side, front, pose);
        return balls;
    }

    static void Leg(List<Ball> balls, Ball body, int side, bool front, Pose pose)
    {
        float k = 1 - pose.Curl / 0.7f; // the legs fold into the ball
        if (k <= 0) return;
        Vector3 attach = body.C + body.B * (side * 0.55f * body.Rad) - body.N * (0.35f * body.Rad);
        Vector3 fwd = new Vector3(body.T.X, body.T.Y, 0);
        fwd = fwd.LengthSquared() < 0.01f ? Vector3.UnitX : Vector3.Normalize(fwd);
        Vector3 lat = new Vector3(-fwd.Y, fwd.X, 0);

        Vector3 foot = new Vector3(attach.X, attach.Y, 1.8f) + lat * (side * 2.5f);
        if (!float.IsNaN(pose.Gait))
        {
            float phase = pose.Gait + (front ^ side > 0 ? MathF.PI : 0);
            foot += fwd * (5f * MathF.Sin(phase));
            foot.Z += 2.5f * MathF.Max(0, MathF.Cos(phase));
        }
        if (front && pose.Reach > 0) foot = Vector3.Lerp(foot, attach + body.T * 8f - body.N * 5f + body.B * (side * 1.5f), pose.Reach);
        foot = Vector3.Lerp(foot, attach - body.N * 2f, pose.Curl);

        Vector3 knee = (attach + foot) / 2 + lat * (side * 1.8f) + (front ? fwd * 1f : -fwd * 1.5f);
        float scale = MathF.Min(1, k * 1.5f);
        float r0 = (front ? 3.2f : 3.8f) * scale, r1 = (front ? 2.3f : 2.6f) * scale;
        for (int i = 0; i <= 14; i++)
        {
            float s = i / 14f;
            Vector3 p = (1 - s) * (1 - s) * attach + 2 * (1 - s) * s * knee + s * s * foot;
            balls.Add(new Ball { C = p, R = r0 + (r1 - r0) * s, Part = s < 0.8f ? Part.Leg : Part.Skin, A = body.A, Rad = body.Rad, T = body.T, N = body.N, B = body.B });
        }

        Vector3 clawDir = front ? Vector3.Normalize(Vector3.Lerp(fwd, Vector3.Normalize(body.T - body.N * 0.6f), pose.Reach)) : fwd;
        float length = (front ? 8.5f : 3.2f) * scale;
        foreach (float turn in new[] { -0.35f, 0f, 0.35f })
        {
            Vector3 d = Vector3.Transform(clawDir, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn));
            for (int i = 0; i <= 8; i++)
            {
                float s = i / 8f;
                Vector3 p = foot + d * (1.2f + length * s) + new Vector3(0, 0, -1.2f * s * s);
                balls.Add(new Ball { C = p, R = ((front ? 1.25f : 1.0f) - 0.6f * s) * scale, Part = Part.Claw, A = body.A, Rad = body.Rad, T = body.T, N = body.N, B = body.B });
            }
        }
    }
}

static class Renderer
{
    // The game's camera: a cell is 48 wide and 32 high, so the ground is foreshortened by 2/3.
    static readonly float SinE = 2f / 3f, CosE = MathF.Sqrt(1 - 4f / 9f);
    static readonly Vector3 ScreenUp = new(0, SinE, CosE), ToViewer = new(0, -CosE, SinE);
    static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.45f, -0.65f, 0.62f)); // camera space: from the top left
    static readonly Vector3 Half = Vector3.Normalize(Light + Vector3.UnitZ);
    const int S = 3;                       // samples per pixel each way
    const float Size = 1.3f;               // model units to pixels: about 2.7 cells from snout to tail tip
    const float AnchorX = 24, AnchorY = 18; // where the animal stands in its cell (players' feet are at about 24, 21)

    static float Frac(float x) => x - MathF.Floor(x);
    static float Hash(int a, int b) { uint h = (uint)(a * 374761393 + b * 668265263); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 1023) / 1023f; }

    public static Sprite Render(List<Ball> balls, int direction)
    {
        // MirDirection: 0 = up the screen (away), then clockwise in 45 degree steps.
        float angle = direction * MathF.PI / 4;
        Vector2 f = new(MathF.Sin(angle), MathF.Cos(angle)), l = new(-f.Y, f.X);
        Vector3 World(Vector3 m) => new(m.X * f.X + m.Y * l.X, m.X * f.Y + m.Y * l.Y, m.Z);
        Vector3 Model(Vector3 w) => new(w.X * f.X + w.Y * f.Y, w.X * l.X + w.Y * l.Y, w.Z);

        int count = balls.Count;
        var sx = new float[count]; var sy = new float[count]; var sd = new float[count];
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            Vector3 c = World(balls[i].C) * Size;
            sx[i] = c.X; sy[i] = -(c.Y * SinE + c.Z * CosE); sd[i] = -c.Y * CosE + c.Z * SinE;
            float br = balls[i].R * Size;
            minX = MathF.Min(minX, sx[i] - br); maxX = MathF.Max(maxX, sx[i] + br);
            minY = MathF.Min(minY, sy[i] - br); maxY = MathF.Max(maxY, sy[i] + br);
        }
        int left = (int)MathF.Floor(minX) - 2, top = (int)MathF.Floor(minY) - 2;
        int w = (int)MathF.Ceiling(maxX) + 2 - left, h = (int)MathF.Ceiling(maxY) + 2 - top;
        int sw = w * S, sh = h * S;
        var depth = new float[sw * sh]; Array.Fill(depth, float.MinValue);
        var hit = new int[sw * sh]; Array.Fill(hit, -1);
        var normal = new Vector3[sw * sh];

        for (int i = 0; i < count; i++)
        {
            float cx = (sx[i] - left) * S, cy = (sy[i] - top) * S, r = balls[i].R * Size * S, d = sd[i] * S;
            int x0 = Math.Max(0, (int)(cx - r)), x1 = Math.Min(sw - 1, (int)(cx + r) + 1);
            int y0 = Math.Max(0, (int)(cy - r)), y1 = Math.Min(sh - 1, (int)(cy + r) + 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy, q = r * r - dx * dx - dy * dy;
                    if (q <= 0) continue;
                    float dz = MathF.Sqrt(q);
                    int p = y * sw + x;
                    if (d + dz <= depth[p]) continue;
                    depth[p] = d + dz; hit[p] = i; normal[p] = new Vector3(dx / r, dy / r, dz / r);
                }
        }

        // Shade every sample, then average them into pixels.
        var colour = new Vector3[sw * sh];
        for (int p = 0; p < colour.Length; p++)
        {
            if (hit[p] < 0) continue;
            Ball b = balls[hit[p]];
            Vector3 n = normal[p];
            Vector3 nm = Model(n.X * Vector3.UnitX - n.Y * ScreenUp + n.Z * ToViewer);
            Vector3 baseColour; float gloss;
            switch (b.Part)
            {
                case Part.Body:
                {
                    float up = Vector3.Dot(nm, b.N);
                    if (up < -0.3f) { baseColour = new Vector3(150, 117, 103); gloss = 0.08f; break; } // the belly has no scales
                    // Overlapping scales; the rounded free edge of each points to the tail, the next row shades its root.
                    float rowLength = Pangolin.RowLength(b.A), u = Pangolin.Rows(b.A);
                    float v = MathF.Atan2(Vector3.Dot(nm, b.B), up) * b.Rad / rowLength;
                    int j = (int)MathF.Floor(u) + 1;
                    float fv = Frac(v + 0.5f * (j & 1)) - 0.5f, tip = 0.4f * (1 - 4 * fv * fv);
                    if (u < j - tip) { j--; fv = Frac(v + 0.5f * (j & 1)) - 0.5f; tip = 0.4f * (1 - 4 * fv * fv); }
                    float fromEdge = u - (j - tip);
                    float shade = fromEdge < 0.12f ? 1.45f : 1.14f - 0.6f * MathF.Min(fromEdge, 1.4f) / 1.4f;
                    if (MathF.Abs(fv) > 0.40f) shade *= 0.62f;
                    shade *= 0.92f + 0.16f * Hash(j, (int)MathF.Floor(v + 0.5f * (j & 1)));
                    float edge = Math.Clamp((up + 0.3f) / 0.25f, 0, 1); // scales give way to skin at the flanks' lower edge
                    baseColour = Vector3.Lerp(new Vector3(150, 117, 103), new Vector3(140, 103, 62) * shade, edge);
                    gloss = 0.45f * edge;
                    break;
                }
                case Part.Skin:
                    baseColour = b.A > 97 ? new Vector3(118, 88, 82) : new Vector3(150, 116, 102); gloss = 0.12f; break;
                case Part.Leg:
                    baseColour = new Vector3(104, 77, 52) * (0.9f + 0.2f * Hash((int)(n.X * 7), (int)(n.Y * 7))); gloss = 0.25f; break;
                case Part.Claw:
                    baseColour = new Vector3(226, 212, 184); gloss = 0.3f; break;
                default:
                    baseColour = new Vector3(20, 14, 14); gloss = 0.9f; break;
            }
            float light = 0.30f + 0.85f * MathF.Max(0, Vector3.Dot(n, Light));
            float spec = MathF.Pow(MathF.Max(0, Vector3.Dot(n, Half)), 18) * gloss;
            colour[p] = baseColour * light + new Vector3(255, 242, 216) * spec;
        }

        var rgba = new byte[w * h * 4];
        var solid = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Vector3 sum = Vector3.Zero; int covered = 0;
                for (int yy = 0; yy < S; yy++)
                    for (int xx = 0; xx < S; xx++)
                    {
                        int p = (y * S + yy) * sw + x * S + xx;
                        if (hit[p] < 0) continue;
                        sum += colour[p]; covered++;
                    }
                if (covered * 2 < S * S) continue;
                sum /= covered;
                int o = (y * w + x) * 4;
                rgba[o] = (byte)Math.Clamp(sum.X, 8, 255); rgba[o + 1] = (byte)Math.Clamp(sum.Y, 6, 255); rgba[o + 2] = (byte)Math.Clamp(sum.Z, 6, 255); rgba[o + 3] = 255;
                solid[y * w + x] = true;
            }
        // A slightly darker rim keeps the outline readable on any ground.
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!solid[y * w + x]) continue;
                bool rim = x == 0 || y == 0 || x == w - 1 || y == h - 1 || !solid[y * w + x - 1] || !solid[y * w + x + 1] || !solid[(y - 1) * w + x] || !solid[(y + 1) * w + x];
                if (!rim) continue;
                int o = (y * w + x) * 4;
                for (int c = 0; c < 3; c++) rgba[o + c] = (byte)Math.Max(6, rgba[o + c] * 0.7f);
            }

        // Crop to the drawn pixels; DXT1 works in 4x4 blocks, so the size is a multiple of 4.
        int cx0 = w, cy0 = h, cx1 = -1, cy1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (solid[y * w + x]) { cx0 = Math.Min(cx0, x); cx1 = Math.Max(cx1, x); cy0 = Math.Min(cy0, y); cy1 = Math.Max(cy1, y); }
        int ow = (cx1 - cx0 + 4) / 4 * 4, oh = (cy1 - cy0 + 4) / 4 * 4;
        var output = new byte[ow * oh * 4];
        for (int y = 0; y < oh && cy0 + y < h; y++)
            for (int x = 0; x < ow && cx0 + x < w; x++)
                Array.Copy(rgba, ((cy0 + y) * w + cx0 + x) * 4, output, (y * ow + x) * 4, 4);
        return new Sprite { Width = ow, Height = oh, OffSetX = (int)AnchorX + left + cx0, OffSetY = (int)AnchorY + top + cy0, Rgba = output };
    }
}

/// <summary>The legacy .Zl layout (version 0, DXT1), as ImageManager/Mir3Library.cs writes it and RenderingCore's MirLibrary reads it.</summary>
static class ZlWriter
{
    const int HeaderSize = 25;
    const byte ShadowType = 49; // no shadow image: the game casts the body's silhouette (as for most monsters)

    public static void Write(string path, SortedDictionary<int, Sprite> sprites)
    {
        var encoder = new BcEncoder();
        encoder.OutputOptions.GenerateMipMaps = false;
        encoder.OutputOptions.Quality = CompressionQuality.BestQuality;
        encoder.OutputOptions.Format = CompressionFormat.Bc1WithAlpha;
        var data = sprites.ToDictionary(s => s.Key, s => encoder.EncodeToRawBytes(s.Value.Rgba, s.Value.Width, s.Value.Height, PixelFormat.Rgba32)[0]);

        int count = sprites.Keys.Max() + 1;
        int headerSize = 4 + count + sprites.Count * HeaderSize;
        int position = headerSize + 4;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(headerSize);
        writer.Write(count);
        for (int i = 0; i < count; i++)
        {
            bool has = sprites.TryGetValue(i, out Sprite s);
            writer.Write(has);
            if (!has) continue;
            writer.Write(position);
            writer.Write((short)s.Width); writer.Write((short)s.Height);
            writer.Write((short)s.OffSetX); writer.Write((short)s.OffSetY);
            writer.Write(ShadowType);
            writer.Write((short)0); writer.Write((short)0); writer.Write((short)0); writer.Write((short)0); // shadow image: none
            writer.Write((short)0); writer.Write((short)0);                                                 // overlay: none
            position += data[i].Length;
        }
        foreach (var pair in sprites) writer.Write(data[pair.Key]);
    }
}

/// <summary>Contact sheets to look at: one PNG per animation, a row per direction, the cell marked.</summary>
static class Preview
{
    public static void Write(string folder, SortedDictionary<int, Sprite> images)
    {
        Directory.CreateDirectory(folder);
        foreach (var (name, start, frames) in Pangolin.Animations)
        {
            const int cellW = 150, cellH = 130, ox = 51, oy = 49; // where the game cell's top-left goes in each box
            int w = cellW * frames, h = cellH * 8;
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 74; px[i + 1] = 84; px[i + 2] = 56; px[i + 3] = 255; }
            for (int dir = 0; dir < 8; dir++)
                for (int f = 0; f < frames; f++)
                {
                    int bx = f * cellW + ox, by = dir * cellH + oy;
                    // the cell: a 48x32 diamond outline like the game's ground grid
                    for (int t = 0; t <= 24; t++)
                        foreach (var (x, y) in new[] { (bx + t, by + 16 - t * 16 / 24), (bx + 48 - t, by + 16 - t * 16 / 24), (bx + t, by + 16 + t * 16 / 24), (bx + 48 - t, by + 16 + t * 16 / 24) })
                            Put(px, w, h, x, y, 120, 130, 96);
                    Sprite s = images[Pangolin.Shape * 1000 + start + dir * 10 + f];
                    for (int y = 0; y < s.Height; y++)
                        for (int x = 0; x < s.Width; x++)
                        {
                            int o = (y * s.Width + x) * 4;
                            if (s.Rgba[o + 3] == 0) continue;
                            Put(px, w, h, bx + s.OffSetX + x, by + s.OffSetY + y, s.Rgba[o], s.Rgba[o + 1], s.Rgba[o + 2]);
                        }
                }
            File.WriteAllBytes(Path.Combine(folder, $"pangolin-{name}.png"), Png(px, w, h));
        }
        Console.WriteLine($"Previews in {folder}");
    }

    static void Put(byte[] px, int w, int h, int x, int y, byte r, byte g, byte b)
    {
        if (x < 0 || y < 0 || x >= w || y >= h) return;
        int o = (y * w + x) * 4; px[o] = r; px[o + 1] = g; px[o + 2] = b;
    }

    static byte[] Png(byte[] rgba, int w, int h)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] body)
        {
            var len = BitConverter.GetBytes(body.Length); Array.Reverse(len); png.Write(len);
            var tb = System.Text.Encoding.ASCII.GetBytes(type); png.Write(tb); png.Write(body);
            var crc = BitConverter.GetBytes(Crc(tb.Concat(body).ToArray())); Array.Reverse(crc); png.Write(crc);
        }
        var head = new byte[13];
        var wb = BitConverter.GetBytes(w); Array.Reverse(wb); wb.CopyTo(head, 0);
        var hb = BitConverter.GetBytes(h); Array.Reverse(hb); hb.CopyTo(head, 4);
        head[8] = 8; head[9] = 6;
        Chunk("IHDR", head); Chunk("IDAT", raw.ToArray()); Chunk("IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
        return ~c;
    }
}
