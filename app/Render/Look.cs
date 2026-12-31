namespace Droplet;

/// <summary>
/// What the glass is made of. Pairs of numbers belong to the two ends of the transparency slider. Another material is another line here;
/// a completely different one would come with its own pixel shader.
/// </summary>
/// <param name="Blur">Strength of the blur, in units of the monitor.</param>
/// <param name="Tint">How much colour lies on it everywhere.</param>
/// <param name="Bevel">Width of the rounded edge.</param>
/// <param name="Depth">How far that edge bends what is behind it.</param>
/// <param name="Vivid">Strengthens the colours behind it.</param>
/// <param name="Ground">How much of the extra tint that text needs is laid on the whole panel and not only around the text.</param>
/// <param name="Calm">Additional blur around text.</param>
/// <param name="Bright">How bright light glass has to be so that dark text can be read on it; Dim is the same for dark glass.</param>
/// <param name="Strong">Least blur of windows that are full of text.</param>
/// <param name="Extra">How much of the additional tint of windows with a lot of text is used.</param>
public sealed record Look(string Id, string Name, string Hint, (double a, double b) Blur, (double a, double b) Tint, float Bevel, float Depth, float Vivid, float Ground, float Mirror, float Rim, float Thick, float Grain, double Extra, float Calm, float Bright, float Dim, double Strong)
{
    public static readonly Look[] All =
    [
        new("clear", "通透", "后面的画面看得最清楚，只把太暗或太亮的地方调到文字能看清", (14, 1.1), (.26, 0), 20, 46, 1.12f, 1, .35f, 1, .06f, 0, .35, 0, .60f, .42f, 10),
        new("thick", "厚重", "边缘更厚，高光和折射更明显，底色均匀", (26, 7), (.46, .12), 30, 78, 1.28f, .85f, .55f, 1.2f, .42f, 0, .8, .7f, .68f, .38f, 15),
        new("frost", "磨砂", "背景柔和均匀，文字最清楚", (44, 20), (.62, .26), 13, 18, 1.5f, 1, .12f, .7f, 0, 1, .6, .7f, .68f, .38f, 22),
    ];
    public static Look Now => All.FirstOrDefault(l => l.Id == Store.S.Look) ?? All[0];
    static double Mix((double a, double b) x) => x.a + (x.b - x.a) * Store.S.Clarity / 100.0;
    public double Sigma => Mix(Blur);
    /// <summary>For windows full of text, over apps that may be full of text as well.</summary>
    public double Deep => Math.Max(Sigma * 1.6, Strong);
    public double Base(double extra) => Math.Clamp(Mix(Tint) + extra * Extra, 0, .92);
}
