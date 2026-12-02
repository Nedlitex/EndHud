namespace EndHud.Vision.Operators;

/// <summary>One operator's own counter, e.g. Laevatain's 熔火 (0–4).</summary>
/// <param name="Id">Stable key used in rotation files, e.g. "melting-flame".</param>
/// <param name="NameZh">As the game names it, e.g. "熔火".</param>
/// <param name="Max">The most the game draws; null when the game sets no maximum (Si's damage stacks).</param>
public sealed record CounterDefinition(string OperatorId, string Id, string NameZh, string NameEn, int? Max)
{
    /// <summary>
    /// No maximum (Si's damage stacks): the count is drawn as a plain number, never as segments out of
    /// a maximum, and the editors offer a long list of values instead of 0 to a maximum.
    /// </summary>
    public bool Uncapped => Max is null;
}

/// <param name="Value">The count; null when it can't be told this reading (covered by an effect).</param>
public sealed record CounterReading(string OperatorId, string CounterId, int? Value);

/// <summary>
/// Operators' own counters, drawn left of the skill-point bar for the controlled operator, and
/// smaller on the squad portraits of the others while in combat (<see cref="PortraitCounters"/>). Each
/// operator draws theirs differently, so each has its own reader here; an operator without one has
/// no counter reading (conditions on it count as unknown). Confirmed on screen so far: Laevatain's
/// 熔火, Typhoeus's 猎矢 and 启示, Zhuang Fangyi's 青霆剑, Si's damage stacks, and Kay's weapons and 热切.
/// </summary>
public static class OperatorCounters
{
    public static readonly CounterDefinition MeltingFlame = new("Laevatain", "melting-flame", "熔火", "Melting Flame", 4);
    public static readonly CounterDefinition HuntingArrow = new("Typhoeus", "hunting-arrow", "猎矢", "Hunting Arrow", 4);
    public static readonly CounterDefinition Sign = new("Typhoeus", "sign", "启示", "Sign", 8);
    public static readonly CounterDefinition Sunderblade = new("Zhuang_Fangyi", "sunderblade", "青霆剑", "Sunderblade", 9);

    // Si's damage stacks, stored by her battle skill. The game sets no maximum (owner, 2026-10-22).
    public static readonly CounterDefinition SiStacks = new("Si", "damage-stacks", "伤害层数", "Damage stacks", Max: null);

    // Kay's one icon with two counts (owner, 2026-12-01): the weapons she holds (she throws one with her
    // combo skill, her battle skill brings them all back) and 热切 (the wiki's "Hot Edgy Naives": one per
    // weapon picked up, all used by her battle skill).
    public static readonly CounterDefinition KayWeapons = new("Kay", "weapons", "武器", "Weapons", 3);
    public static readonly CounterDefinition KayHotEdgyNaives = new("Kay", "hot-edgy-naives", "热切", "Hot Edgy Naives", 3);

    public static IReadOnlyList<CounterDefinition> Definitions { get; } = [MeltingFlame, HuntingArrow, Sign, Sunderblade, SiStacks, KayWeapons, KayHotEdgyNaives];

    public static IEnumerable<CounterDefinition> For(string operatorId) => Definitions.Where(d => d.OperatorId == operatorId);

    /// <summary>
    /// The controlled operator's counters, once the squad is identified: none when no slot is
    /// clearly controlled (cutscenes, menus) or the controlled operator isn't recognised. None either
    /// for the squad panel remembered while it's out of sight (<see cref="PartyState.ReadingsSinceSeen"/>):
    /// the frame is something else then, e.g. Si's ultimate cutscene, whose pink read as a full flower.
    /// </summary>
    public static IReadOnlyList<CounterReading> ReadControlled(Frame frame, PartyState state)
    {
        if (state.ReadingsSinceSeen > 0 || state.ActiveSlot is not { } slot || slot > state.Slots.Count) return [];
        return state.Slots[slot - 1].Operator?.Operator.Id is { } id ? Read(frame, id) : [];
    }

    /// <summary>
    /// The squad's counters this reading: the controlled operator's beside the HP bar, and the
    /// others' on their squad portraits (<see cref="PortraitCounters"/>).
    /// </summary>
    public static IReadOnlyList<CounterReading> ReadSquad(Frame frame, PartyState state) =>
        [.. ReadControlled(frame, state), .. PortraitCounters.Read(frame, state)];

    /// <summary>Read the counters of <paramref name="operatorId"/>, which must be the controlled operator.</summary>
    public static IReadOnlyList<CounterReading> Read(Frame frame, string operatorId)
    {
        var place = CounterPlace.BesideHpBar(frame);
        return [.. For(operatorId).Select(counter => new CounterReading(operatorId, counter.Id, ReadAt(frame, counter, place)))];
    }

    /// <summary>
    /// One counter, drawn where <paramref name="place"/> says: beside the HP bar, or smaller on a
    /// squad portrait (<see cref="PortraitCounters"/>). The drawing is the same either way.
    /// </summary>
    internal static int? ReadAt(Frame frame, CounterDefinition counter, CounterPlace place) =>
        place.OnPortrait && !PortraitCounters.OutlineShows(frame, counter, place) ? null
        : counter == MeltingFlame ? ReadPetals(frame, place)
        : counter == HuntingArrow ? ReadArrows(frame, place)
        // On a portrait the dots are read only with the arrow bars beside them: dots dimmed by something
        // over the portrait (an on-screen display's backdrop) are grey like unlit ones, while the bars
        // then read as neither. Every portrait of the fixtures with its dots read had its bars read too.
        : counter == Sign ? place.OnPortrait && ReadArrows(frame, place) is null ? null : ReadSigns(frame, place)
        : counter == Sunderblade ? ReadSunderblades(frame, place)
        : counter == SiStacks ? ReadSiStacks(frame, place)
        : counter == KayWeapons ? ReadKay(frame, place).Weapons
        : counter == KayHotEdgyNaives ? ReadKay(frame, place).HotEdgyNaives
        : null;

    /// <summary>
    /// Kay's icon, left of the HP bar: a dark triangle holding three large orange blades in a pinwheel
    /// (her weapons) and three small red triangles at its corners (热切). Each is lit or dark; unlit ones
    /// are the triangle's own dark. Weapons go out lower-left blade first, then lower-right, the top one
    /// last; 热切 lights top-left first, then right, then bottom. Any part neither lit nor dark (her
    /// battle skill's flash turns the icon bright yellow, an effect over it), or lit out of that order,
    /// is unknown. With no blade lit the icon is one dark triangle, which a dark screen looks like too,
    /// so it counts only where the triangle shows darker than what's round it (<see cref="KaySilhouetteShows"/>).
    /// </summary>
    private static (int? Weapons, int? HotEdgyNaives) ReadKay(Frame frame, CounterPlace place)
    {
        var blades = new bool[KayBlades.Length];
        for (int i = 0; i < KayBlades.Length; i++)
        {
            switch (KayPart(frame, place, KayBlades[i], KayBladeHalfSize))
            {
                case KayLit.Orange: blades[i] = true; break;
                case KayLit.Dark: break;
                default: return (null, null);
            }
        }
        int weapons = blades.Count(b => b);
        if (weapons == 0 && !KaySilhouetteShows(frame, place)) return (null, null);
        int? weaponCount = blades.Take(weapons).All(b => b) ? weapons : null; // the first ones, in the order they stay

        var corners = new List<bool>(KayCorners.Length);
        foreach (var corner in KayCorners)
        {
            var part = KayPart(frame, place, corner, KayCornerHalfSize);
            if (part == KayLit.Red) corners.Add(true);
            else if (part == KayLit.Dark) corners.Add(false);
            else return (weaponCount, null);
        }
        int lit = corners.Count(c => c);
        return (weaponCount, corners.Take(lit).All(c => c) ? lit : null);
    }

    private enum KayLit { Neither, Orange, Red, Dark }

    private static KayLit KayPart(Frame frame, CounterPlace place, (int X, int Y) at, int half)
    {
        var r = place.Map(new PixelRect(at.X - half, at.Y - half, 2 * half + 1, 2 * half + 1)).ClampTo(frame.Width, frame.Height);
        if (r.IsEmpty) return KayLit.Neither;
        int n = 0, orange = 0, red = 0, dark = 0;
        for (int y = r.Y; y < r.Bottom; y++)
        for (int x = r.X; x < r.Right; x++)
        {
            var (cr, cg, cb) = frame.GetPixel(x, y);
            n++;
            if (cr >= 190 && cg is >= 110 and <= 200 && cb <= 120) orange++;
            else if (cr >= 100 && cr >= 2 * cg && cr * 5 >= cb * 8) red++; // by hue: the thin tips shade darker
            else if (Math.Max(cr, Math.Max(cg, cb)) < KayDarkBelow) dark++;
        }
        return orange > n * ArrowBarShare ? KayLit.Orange
            : red > n * KayRedShare ? KayLit.Red
            : dark > n * ArrowBarShare ? KayLit.Dark
            : KayLit.Neither;
    }

    /// <summary>
    /// The dark triangle shows against what's round it: at <see cref="KaySilhouettePairs"/>, a point of the
    /// triangle's body and a point just outside its edge, the outside at least <see cref="KaySilhouetteContrast"/>
    /// brighter, on all but one pair. A black or dark screen (loading, a cutscene, night scenery) fails it.
    /// </summary>
    internal static bool KaySilhouetteShows(Frame frame, CounterPlace place) =>
        KaySilhouettePairs.Count(p => Mean(frame, place, p.Outside) - Mean(frame, place, p.Inside) >= KaySilhouetteContrast) >= KaySilhouettePairs.Length - 1;

    /// <summary>The brightest channel, averaged over 3 x 3 pixels round a point.</summary>
    private static double Mean(Frame frame, CounterPlace place, (int X, int Y) at)
    {
        var p = place.Map(new PixelRect(at.X, at.Y, 1, 1));
        double sum = 0;
        int n = 0;
        for (int y = p.Y - 1; y <= p.Y + 1; y++)
        for (int x = p.X - 1; x <= p.X + 1; x++)
        {
            if ((uint)x >= (uint)frame.Width || (uint)y >= (uint)frame.Height) continue;
            var (r, g, b) = frame.GetPixel(x, y);
            sum += Math.Max(r, Math.Max(g, b));
            n++;
        }
        return n == 0 ? 0 : sum / n;
    }

    // Kay's icon, measured at 4K on the owner's Kay recording (Fixtures/kay), bottom-centre anchored. The blades'
    // centroids, in the order they stay (top, lower-right, lower-left): 120 degrees apart round (1534, 1975). At the
    // centre pixels, every 0.5 s with the icon read beside the HP bar: lit orange R 233-255, G 157-182, B 61-95; unlit,
    // the triangle's dark, every channel 50 or under.
    private static readonly (int X, int Y)[] KayBlades = [(1540, 1961), (1542, 1988), (1520, 1975)];
    private const int KayBladeHalfSize = 3;
    // The small corner triangles' centroids, in the order they light: top-left and right as measured lit (1 and 2
    // stacks); the bottom one, never lit in the recording, the right one turned another 120 degrees round the
    // blades' centre (it lands in the triangle's dark bottom corner, as the other two do unlit). Lit: red, R 216-249,
    // G and B 56-82 at the centre pixel; on the portrait the small window takes in the tips, shaded to R 80-160 (G and
    // B still under half of R), so red is told by hue: R at least twice G and 1.6 times B.
    private static readonly (int X, int Y)[] KayCorners = [(1512, 1952), (1564, 1970), (1524, 2005)];
    private const int KayCornerHalfSize = 2;
    private const double KayRedShare = 0.5;
    private const int KayDarkBelow = 75;
    // Inside the triangle's body (dark whatever the counts) and just outside its edge: the top edge, the top-left
    // corner, the left edge, the bottom tip, the right edge, the top-right corner. Every 0.5 s of the recording,
    // beside the HP bar and on her portrait: where the blades were read, 268 of 302 readings passed 5 or 6 pairs (the
    // rest on scenery as bright as the icon's own glow, or as dark as it: a 0 there reads unknown); the black
    // loading screen and the dark or whited-out screens 0-3. Never measured on a real 0: she held 1 to 3 throughout.
    private static readonly ((int X, int Y) Inside, (int X, int Y) Outside)[] KaySilhouettePairs =
    [
        ((1545, 1951), (1545, 1940)), ((1500, 1944), (1490, 1958)), ((1517, 1990), (1500, 1990)),
        ((1527, 2020), (1540, 2020)), ((1563, 1978), (1580, 1978)), ((1565, 1951), (1578, 1944)),
    ];
    private const double KaySilhouetteContrast = 25;

    /// <summary>
    /// Laevatain's 熔火: a four-petal flower left of the skill-point bar. 0 stacks: every petal dark;
    /// 1–3: that many petals white (with the numeral I–III beside them); 4: the whole flower pink
    /// (with IV). Petals are judged as a whole, so the thin numeral strokes don't count as a petal.
    /// </summary>
    private static int? ReadPetals(Frame frame, CounterPlace place)
    {
        var centre = place.Map(new PixelRect(FlowerCentreX, FlowerCentreY, 1, 1));
        double s = place.Scale;

        int lit = 0, pinkPetals = 0, darkPetals = 0;
        foreach (var (qx, qy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            int n = 0, white = 0, pink = 0, dark = 0;
            var levels = new List<int>();
            for (double r = PetalInner * s; r <= PetalOuter * s; r += 1)
            for (double a = 20; a <= 70; a += 5)
            {
                double rad = a * Math.PI / 180;
                int x = (int)Math.Round(centre.X + qx * r * Math.Cos(rad)), y = (int)Math.Round(centre.Y + qy * r * Math.Sin(rad));
                if ((uint)x >= (uint)frame.Width || (uint)y >= (uint)frame.Height) continue;
                var (cr, cg, cb) = frame.GetPixel(x, y);
                int max = Math.Max(cr, Math.Max(cg, cb)), min = Math.Min(cr, Math.Min(cg, cb));
                n++;
                levels.Add(max);
                if (min > 170) white++;
                else if (cr > 170 && cr - cg > 70 && cb > cg) pink++;
                else if (max < 110 && max - min < 40) dark++;
            }
            if (n == 0) return null;
            if (white > n * PetalShare) lit++;
            else if (pink > n * PinkPetalShare) pinkPetals++;
            else if (dark > n * PetalShare)
            {
                // On a portrait an unlit petal is grey; near black, or a lit one dimmed to grey, is the flower
                // seen through something dark (an on-screen display's backdrop read 3 stacks as 0). Beside the
                // HP bar, on the HUD's own dark backing, unlit petals are darker (measured there: 0 stacks read).
                levels.Sort();
                if (place.OnPortrait && levels[levels.Count / 2] is < UnlitPetalFrom or > UnlitPetalTo) return null;
                darkPetals++;
            }
        }

        if (pinkPetals >= 3) return 4;
        if (pinkPetals > 0 || lit + darkPetals < 4) return null; // not the flower: covered, or not shown
        return lit;
    }

    /// <summary>
    /// Typhoeus's 猎矢: four slanted bars stacked left of the skill-point bar, one lit cyan per
    /// arrow; the others grey. Lit bars drain from the top as she shoots, but the count is what's
    /// read, not which bars. With all four, a white streak sweeps over them: lit bars run from cyan
    /// to near white, but always with green and blue at full. Null when any bar is neither lit nor
    /// grey: the icon dims to a pale teal while she hovers, which can't be told apart reliably.
    /// </summary>
    private static int? ReadArrows(Frame frame, CounterPlace place)
    {
        int lit = 0;
        bool litAbove = false; // a lit bar above a grey one: not the icon as drawn (it's moving, or covered)
        foreach (int barY in ArrowBarY)
        {
            var r = place.Map(new PixelRect(ArrowBarX, barY - ArrowBarHalfHeight, ArrowBarWidth, 2 * ArrowBarHalfHeight + 1))
                .ClampTo(frame.Width, frame.Height);
            if (r.IsEmpty) return null;
            int n = 0, cyan = 0, grey = 0;
            for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                var (cr, cg, cb) = frame.GetPixel(x, y);
                int max = Math.Max(cr, Math.Max(cg, cb)), min = Math.Min(cr, Math.Min(cg, cb));
                n++;
                if (cg >= 220 && cb >= 190) cyan++;
                else if (max - min <= 20 && max >= 70 && max <= 160) grey++;
            }
            if (cyan > n * ArrowBarShare)
            {
                lit++;
                litAbove = true;
            }
            else if (grey <= n * ArrowBarShare || litAbove) return null;
        }
        return lit;
    }

    /// <summary>
    /// Typhoeus's 启示: eight dots in two columns right of her arrow bars, lit white one per Sign
    /// (filling from the bottom row up, left dot first), grey otherwise. Null when any dot is neither,
    /// or when the lit ones aren't in that order (the HUD moving, or something over it).
    /// </summary>
    private static int? ReadSigns(Frame frame, CounterPlace place)
    {
        var lit = new List<bool>(8);
        foreach (int rowY in ArrowBarY.Reverse())
        foreach (int dotX in SignDotX)
        {
            var r = place.Map(new PixelRect(dotX - SignDotHalfSize, rowY - SignDotHalfSize, 2 * SignDotHalfSize + 1, 2 * SignDotHalfSize + 1))
                .ClampTo(frame.Width, frame.Height);
            if (r.IsEmpty) return null;
            int n = 0, white = 0, grey = 0;
            for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                var (cr, cg, cb) = frame.GetPixel(x, y);
                int max = Math.Max(cr, Math.Max(cg, cb)), min = Math.Min(cr, Math.Min(cg, cb));
                n++;
                if (min >= 190 && max - min <= 40) white++;
                else if (max - min <= 40 && max >= 80 && max <= 175) grey++;
            }
            if (white > n * ArrowBarShare) lit.Add(true);
            else if (grey > n * ArrowBarShare) lit.Add(false);
            else return null;
        }
        int count = lit.Count(l => l);
        return lit.Take(count).All(l => l) ? count : null; // the first ones, bottom up
    }

    /// <summary>
    /// Zhuang Fangyi's 青霆剑: a diamond-shaped grid of nine cells (rows of 1, 2, 3, 2, 1) left of the
    /// skill-point bar, one lit cyan per sword, dark grey otherwise; the game prints the count beside
    /// it. Null when any cell is neither (the HUD hidden by an animation, a flash over it).
    /// </summary>
    private static int? ReadSunderblades(Frame frame, CounterPlace place)
    {
        int lit = 0;
        foreach (var (cx, cy) in SunderbladeCells)
        {
            var r = place.Map(new PixelRect(cx - SunderbladeHalfSize, cy - SunderbladeHalfSize, 2 * SunderbladeHalfSize + 1, 2 * SunderbladeHalfSize + 1))
                .ClampTo(frame.Width, frame.Height);
            if (r.IsEmpty) return null;
            int n = 0, cyan = 0, grey = 0;
            for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                var (cr, cg, cb) = frame.GetPixel(x, y);
                int max = Math.Max(cr, Math.Max(cg, cb)), min = Math.Min(cr, Math.Min(cg, cb));
                n++;
                if (cg >= 200 && cb >= 170 && cg - cr >= 40) cyan++;
                else if (max - min <= 25 && max >= 70 && max <= 150) grey++;
            }
            if (cyan > n * ArrowBarShare) lit++;
            else if (grey <= n * ArrowBarShare) return null;
        }
        return lit;
    }

    /// <summary>
    /// Si's damage stacks, left of the HP bar where Laevatain's flower is: 0 is a hollow green
    /// four-lobed flower with no number; from 1 a green cross with a white number on it
    /// (<see cref="BadgeNumber"/>), as many digits as it takes. Null when neither is there (covered,
    /// the cast's flash, or the HUD shaken by a hit), or when the number can't be told.
    /// </summary>
    private static int? ReadSiStacks(Frame frame, CounterPlace place)
    {
        double share = SiGreenShare(frame, place);
        if (share < SiGreenMin) return null; // no badge: another operator's HUD, or something over it (on a portrait, see PortraitCounters.SiBadgeAbsent)
        if (BadgeNumber.Read(frame, place.Map(SiStacksArea)) is { } stacks) return stacks;
        return share >= SiFlowerGreenMin ? 0 : null; // the hollow flower is nearly half green; a cross with a number on it far less
    }

    /// <summary>The share of bright green in Si's badge area; 0 when the area is off the frame.</summary>
    internal static double SiGreenShare(Frame frame, CounterPlace place)
    {
        var badge = place.Map(SiBadgeArea).ClampTo(frame.Width, frame.Height);
        if (badge.IsEmpty) return 0;
        int n = 0, green = 0;
        for (int y = badge.Y; y < badge.Bottom; y++)
        for (int x = badge.X; x < badge.Right; x++)
        {
            var (cr, cg, cb) = frame.GetPixel(x, y);
            n++;
            if (cg - Math.Max(cr, cb) >= 60 && cg >= 120) green++;
        }
        return green / (double)n;
    }

    // Si's badge, measured at 4K on the owner's Si fight (Fixtures/si), bottom-centre anchored: the
    // whole badge, and its share of bright green. Badges with a number: 0.024–0.079 (the cross is
    // mostly hidden by the digits and its dark outline); the zero flower 0.45–0.46; every other
    // operator's HUD here (Fixtures/battle-hud, Fixtures/counters) at most 0.001.
    internal static readonly PixelRect SiBadgeArea = new(1511, 1956, 52, 54);
    internal const double SiGreenMin = 0.012;
    private const double SiFlowerGreenMin = 0.3;

    // The nine cells' centres, measured at 4K on the owner's recording (Fixtures/counters, zhuang-*),
    // bottom-centre anchored. Lit: G 220-255, B 190-233, R 145-180; unlit grey 100-125.
    private static readonly (int X, int Y)[] SunderbladeCells =
        [(1523, 1948), (1510, 1961), (1536, 1961), (1496, 1974), (1523, 1974), (1548, 1973), (1510, 1987), (1535, 1987), (1523, 2000)];
    private const int SunderbladeHalfSize = 2;

    // Measured at 4K on a recording of the owner's fight (Fixtures/counters, native-*), bottom-centre
    // anchored: the bars' middle rows (the dots share them) and the straight part of each bar.
    private static readonly int[] ArrowBarY = [1959, 1973, 1987, 2001];
    private const int ArrowBarX = 1512;
    private const int ArrowBarWidth = 28;
    private const int ArrowBarHalfHeight = 2;
    // Lit bars: G and B at or near 255 (R from 50 for cyan up to 250 under the white streak);
    // empty ones neutral grey 85-130; the dimmed teal G about 190.
    private const double ArrowBarShare = 0.6;
    // The two dot columns' centres; lit dots measured 215-255 on every channel, unlit grey 100-150.
    private static readonly int[] SignDotX = [1552, 1567];
    private const int SignDotHalfSize = 2;

    // Si's badge, measured at 4K on the owner's Si fight (Fixtures/si), bottom-centre anchored: where
    // its number is drawn (digits 26 px tall, centred on x 1536, in the dark middle of the cross).
    internal static readonly PixelRect SiStacksArea = new(1503, 1960, 66, 42);

    // Measured on the battle recording at 4K (bottom-centre anchored).
    private const int FlowerCentreX = 1535;
    private const int FlowerCentreY = 1982;
    private const int PetalInner = 10;
    private const int PetalOuter = 30;
    // A lit petal measured 0.65 white, a dark one 0.86 dark; a pink one only 0.39–0.47 bright pink
    // (it shades darker towards its edge).
    private const double PetalShare = 0.5;
    // An unlit petal's middle level (brightest channel): 54-67 on the flowers on Laevatain's portrait
    // (Fixtures/portrait-counters); under a display's 55 % black backdrop 23-30, and a lit petal 85-93.
    private const int UnlitPetalFrom = 40;
    private const int UnlitPetalTo = 80;
    private const double PinkPetalShare = 0.3;
}
