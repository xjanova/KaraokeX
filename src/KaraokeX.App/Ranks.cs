namespace KaraokeX.App;

/// <summary>The level grows with what somebody sings, the rank with the gifts that come in.</summary>
internal static class Ranks
{
    /// <summary>Gift points a rank starts at (one point is one coin), and its name. The frame around the face has the same number.</summary>
    public static readonly (int Points, string Name)[] Tiers =
        [(0, "หัดร้อง"), (200, "เสียงใส"), (600, "ขวัญใจเพื่อน"), (1_500, "ดาวประจำซอย"), (3_500, "ดาวงานวัด"),
         (8_000, "ดาวรุ่ง"), (18_000, "นักร้องนำ"), (40_000, "ซูเปอร์สตาร์"), (80_000, "ดาวค้างฟ้า"), (150_000, "ตำนาน")];

    /// <summary>1 to 10.</summary>
    public static int Rank(long points)
    {
        var r = 1;
        while (r < Tiers.Length && points >= Tiers[r].Points) r++;
        return r;
    }

    public static string Name(int rank) => Tiers[Math.Clamp(rank, 1, Tiers.Length) - 1].Name;

    /// <summary>Experience a level starts at: 0, 100, 250, 450 … every step takes 50 more than the one before.</summary>
    public static long From(int level) => 25L * (level - 1) * (level + 2);

    public static int Level(long xp) => (int)((Math.Sqrt(9 + 4 * Math.Max(0, xp) / 25.0) - 1) / 2);

    /// <summary>
    /// A full song brings its score. What was skipped or cut off does not count, and a song of a few seconds brings
    /// only its share, so that nobody grows by singing three notes again and again.
    /// </summary>
    public static int Xp(int score, double share, double seconds) => (int)Math.Round(Math.Clamp(score, 0, 100) * Math.Clamp(share, 0, 1) * Math.Clamp(seconds / 90, 0, 1));
}
