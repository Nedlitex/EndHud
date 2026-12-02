namespace EndHud.Vision.Operators;

/// <summary>
/// Where a counter's drawing is on this frame. The readers in <see cref="OperatorCounters"/> are
/// measured at 4K beside the controlled operator's HP bar (bottom-centre anchored); the game draws
/// the same counter smaller on the operator's squad portrait (bottom-left anchored), so a place
/// maps the one onto the other: shifted to the portrait and scaled by <see cref="Size"/>.
/// </summary>
internal readonly struct CounterPlace
{
    // The point every portrait placement is measured from: the middle of the drawing beside the HP
    // bar (Laevatain's flower centre; Si's badge and the others are drawn around it).
    private const double AnchorX = 1535, AnchorY = 1982;

    private readonly UiScaler _ui;
    private readonly int _height;
    private readonly bool _atPortrait;
    private readonly double _x, _y;

    private CounterPlace(UiScaler ui, int height, bool atPortrait, double x, double y, double size)
    {
        _ui = ui;
        _height = height;
        _atPortrait = atPortrait;
        _x = x;
        _y = y;
        Size = size;
    }

    /// <summary>On a squad portrait rather than beside the HP bar.</summary>
    public bool OnPortrait => _atPortrait;

    /// <summary>How much smaller than beside the HP bar the drawing is (1 there).</summary>
    public double Size { get; }

    /// <summary>Pixels per 4K pixel of the drawing as it's drawn here.</summary>
    public double Scale => _ui.Scale * Size;

    /// <summary>Beside the controlled operator's HP bar, where the readers were measured.</summary>
    public static CounterPlace BesideHpBar(Frame frame) => new(new UiScaler(frame.Width, frame.Height), frame.Height, false, 0, 0, 1);

    /// <summary>
    /// On a squad portrait: the anchor point beside the HP bar lands on (<paramref name="x"/>,
    /// <paramref name="y"/>), in 4K bottom-left anchored coordinates, and the drawing is
    /// <paramref name="size"/> times as big.
    /// </summary>
    public static CounterPlace AtPortrait(Frame frame, double x, double y, double size) =>
        new(new UiScaler(frame.Width, frame.Height), frame.Height, true, x, y, size);

    /// <summary>A rectangle measured at 4K beside the HP bar, as drawn here on this frame.</summary>
    public PixelRect Map(PixelRect reference)
    {
        if (!_atPortrait) return _ui.BottomCenter(reference);
        double x = _x + (reference.X - AnchorX) * Size, y = _y + (reference.Y - AnchorY) * Size;
        double s = _ui.Scale;
        return new PixelRect(
            (int)Math.Round(x * s),
            _height - (int)Math.Round((UiScaler.ReferenceHeight - y) * s),
            Math.Max(1, (int)Math.Round(reference.Width * Size * s)),
            Math.Max(1, (int)Math.Round(reference.Height * Size * s)));
    }
}

/// <summary>
/// Counters of the operators who aren't controlled. The game draws each operator's counter on
/// their squad portrait, at its lower left, the same drawing as beside the HP bar made smaller, so
/// the same readers (<see cref="OperatorCounters.ReadAt"/>) read it there.
/// </summary>
public static class PortraitCounters
{
    /// <summary>
    /// The counters on the portraits of the recognised operators who aren't controlled. None when no
    /// slot is clearly controlled, when the squad panel is remembered rather than seen
    /// (<see cref="PartyState.ReadingsSinceSeen"/>), out of combat, or in the controller layouts
    /// (not recorded yet). Out of combat the game draws no counter on a portrait: the level text is
    /// there instead of the combo bars (all four recordings), and as a fight ends the dimmed portrait
    /// read as Typhoeus's empty bars and dots. The combo bars are the sign of combat here rather than
    /// <see cref="PartyState.InCombat"/>, which also needs the skill points, unreadable for a moment
    /// when a segment fills.
    /// </summary>
    public static IReadOnlyList<CounterReading> Read(Frame frame, PartyState state)
    {
        if (state.ReadingsSinceSeen > 0 || !state.Slots.Any(s => s.Combo is not null)
            || state.ActiveSlot is not { } active || state.Layout != HudLayout.KeyboardMouse) return [];
        var readings = new List<CounterReading>();
        foreach (var slot in state.Slots)
        {
            if (slot.Number == active || slot.Empty || slot.Dead || slot.Operator?.Operator.Id is not { } id) continue;
            foreach (var counter in OperatorCounters.For(id))
            {
                if (PlaceOn(frame, state.Layout, slot.Number, counter) is not { } place) continue; // not seen on a portrait yet
                int? value = OperatorCounters.ReadAt(frame, counter, place);
                // Si's badge gone from her portrait in combat is 0 (owner, 2026-10-23); told only where it's clear.
                if (value is null && counter == OperatorCounters.SiStacks && state.InCombat && SiBadgeAbsent(frame, place)) value = 0;
                readings.Add(new CounterReading(id, counter.Id, value));
            }
        }
        return readings;
    }

    /// <summary>
    /// Si's badge clearly not drawn on her portrait: no badge green, and her portrait's own art shows
    /// where the badge would be (her grey hair bun and the pale strand right of it), as it does with
    /// nothing over it. A badge of any number (its dark outline and green cross), an effect or flash
    /// over the corner, or the portrait tinted, dimmed or faded changes the art's colours there, so
    /// those stay unknown. Read in full combat only (<see cref="PartyState.InCombat"/>, combo bars and
    /// skill points): as a fight ends the skill points go first, while the level text fades in under
    /// the portrait, a little too faint to tell from light scenery.
    /// </summary>
    internal static bool SiBadgeAbsent(Frame frame, CounterPlace place) =>
        OperatorCounters.SiGreenShare(frame, place) < OperatorCounters.SiGreenMin && SiArtDifference(frame, place) <= SiArtTolerance;

    /// <summary>
    /// How far Si's badge area is from her bare portrait art: the badge area (as mapped here) cut into
    /// 6 × 6 cells, and over the cells that are her art, the largest difference of a cell's mean on any
    /// channel from <see cref="SiArt"/>.
    /// </summary>
    internal static double SiArtDifference(Frame frame, CounterPlace place)
    {
        var r = place.Map(OperatorCounters.SiBadgeArea).ClampTo(frame.Width, frame.Height);
        if (r.Width < SiArtGrid || r.Height < SiArtGrid) return double.PositiveInfinity;
        double worst = 0;
        foreach (var (cell, art) in SiArt)
        {
            int i = cell % SiArtGrid, j = cell / SiArtGrid;
            int x0 = r.X + i * r.Width / SiArtGrid, x1 = r.X + (i + 1) * r.Width / SiArtGrid;
            int y0 = r.Y + j * r.Height / SiArtGrid, y1 = r.Y + (j + 1) * r.Height / SiArtGrid;
            double sr = 0, sg = 0, sb = 0;
            int n = 0;
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var (cr, cg, cb) = frame.GetPixel(x, y);
                sr += cr; sg += cg; sb += cb;
                n++;
            }
            if (n == 0) return double.PositiveInfinity;
            worst = Math.Max(worst, Math.Max(Math.Abs(sr / n - art.R), Math.Max(Math.Abs(sg / n - art.G), Math.Abs(sb / n - art.B))));
        }
        return worst;
    }

    private const int SiArtGrid = 6;

    // Measured every 0.5 s on the owner's two recordings with Si switched out (test_si_background1,
    // Si in slot 1; test_laevatine_background1, slot 3; 4K), against what's on her portrait by eye:
    // - the 72 in-combat frames with no badge on a clear portrait (scenery of every colour, red,
    //   white, blue, behind it): 3.6-20.2;
    // - with the badge drawn (85 frames, the zero flower and 1-27): 127 or more;
    // - in full combat where it can't be told (a cutscene, an effect or a flash over the corner, the
    //   portrait tinted red, dimmed or faded see-through): 62.1 or more. The one frame closer, 10.3,
    //   is the fight ending (level text fading in) with the skill points already gone.
    // 40 is twice the farthest clear frame and 22 under the nearest that can't be told.
    internal const double SiArtTolerance = 40;

    // Si's bare art, cell (row-major in the 6 x 6 grid) and its mean colour: the mean over those 72
    // frames. Only cells that are her art on every one of them (the largest difference from the mean
    // at most 25 on every channel): the bun and the strand. The left column and the bottom rows show
    // the scenery through the portrait's edge and aren't used.
    private static readonly (int Cell, (double R, double G, double B) Colour)[] SiArt =
    [
        (1, (161, 170, 158)), (2, (167, 178, 163)), (3, (133, 145, 128)), (4, (158, 169, 151)), (5, (191, 194, 174)),
        (7, (160, 170, 158)), (8, (169, 181, 166)), (9, (146, 159, 143)), (10, (152, 165, 148)), (11, (194, 201, 182)),
        (13, (138, 149, 137)), (14, (150, 165, 150)), (15, (141, 156, 141)), (16, (144, 157, 142)), (17, (192, 202, 181)),
        (20, (123, 139, 126)), (21, (116, 132, 119)), (22, (114, 128, 115)), (23, (190, 201, 180)),
        (27, (80, 92, 83)), (28, (86, 98, 87)), (29, (186, 197, 177)),
    ];

    /// <summary>Where <paramref name="counter"/> is drawn on slot <paramref name="slot"/>'s portrait (1-based); null if not measured.</summary>
    internal static CounterPlace? PlaceOn(Frame frame, HudLayout layout, int slot, CounterDefinition counter)
    {
        if (!Placements.TryGetValue(counter.Id, out var at)) return null;
        var squad = SquadGeometry.For(layout);
        var (first, portrait) = (squad.Portrait(0), squad.Portrait(slot - 1));
        return CounterPlace.AtPortrait(frame, at.X + portrait.X - first.X, at.Y + portrait.Y - first.Y, at.Size);
    }

    /// <summary>
    /// Whether the drawing's dark outline shows where it should: each pair is a point on the outline
    /// and a point of the drawing beside it (4K, beside the HP bar), and the outline must be clearly
    /// the darker of the two. Beside the HP bar the drawing sits on the HUD's own dark backing; on a
    /// portrait it sits on art and scenery of any colour, and on portraits with no counter grey hair
    /// read as Typhoeus's empty bars and Zhuang Fangyi's empty cells. True for a counter without
    /// pairs: Si's badge has its own checks, and Laevatain's flower has no outline that tells it
    /// from a portrait (see <see cref="OutlinePairs"/>).
    /// </summary>
    internal static bool OutlineShows(Frame frame, CounterDefinition counter, CounterPlace place) =>
        OutlineContrasts(frame, counter, place) is not { } contrasts
        || contrasts.Count(c => c >= OutlineContrast) >= contrasts.Length * OutlineShare;

    /// <summary>Per pair, how much darker the outline point is; null for a counter without pairs.</summary>
    internal static double[]? OutlineContrasts(Frame frame, CounterDefinition counter, CounterPlace place) =>
        OutlinePairs.TryGetValue(counter.Id, out var pairs)
            ? [.. pairs.Select(p => Brightness(frame, place, p.Light, darkest: false) - Brightness(frame, place, p.Dark, darkest: true))]
            : null;

    /// <summary>The brightest channel around a point (3 x 3 pixels): the darkest of them, or their mean.</summary>
    private static double Brightness(Frame frame, CounterPlace place, (double X, double Y) at, bool darkest)
    {
        var p = place.Map(new PixelRect((int)Math.Floor(at.X), (int)Math.Floor(at.Y), 1, 1));
        double sum = 0, min = 255;
        int n = 0;
        for (int y = p.Y - 1; y <= p.Y + 1; y++)
        for (int x = p.X - 1; x <= p.X + 1; x++)
        {
            if ((uint)x >= (uint)frame.Width || (uint)y >= (uint)frame.Height) continue;
            var (r, g, b) = frame.GetPixel(x, y);
            int v = Math.Max(r, Math.Max(g, b));
            sum += v;
            min = Math.Min(min, v);
            n++;
        }
        return n == 0 ? 0 : darkest ? min : sum / n;
    }

    // Measured on the fixtures (Fixtures/portrait-counters), every portrait of an operator who isn't
    // controlled: with the outline at least 25 darker, the drawn icons had all their pairs (100 %;
    // Typhoeus's two arrow-fill flashes 23-25 %, which then read as unknown), the portraits without a
    // counter at most 58 % (Typhoeus's pairs) and 50 % (Zhuang Fangyi's).
    internal const double OutlineContrast = 25;
    internal const double OutlineShare = 0.8;

    // Laevatain's flower has none: the outline round its petals' tips was clear on 67-92 % of the
    // pairs on drawn flowers and on up to 83 % on portraits without one, at every radius (32-38) and
    // contrast (10-25) tried; its seam between the lower petals did no better. It is read only on
    // Laevatain's own portrait, where the flower was drawn in every in-combat frame recorded.
    private static readonly Dictionary<string, ((double X, double Y) Dark, (double X, double Y) Light)[]> OutlinePairs = BuildOutlinePairs();

    private static Dictionary<string, ((double X, double Y) Dark, (double X, double Y) Light)[]> BuildOutlinePairs()
    {
        // Typhoeus's icon: the dark line above and below each bar (bars 14 apart), against the bar.
        var bars = new List<((double, double), (double, double))>();
        foreach (int y in new[] { 1959, 1973, 1987, 2001 })
        for (int x = 1516; x <= 1536; x += 4)
        {
            bars.Add(((x, y - 7), (x, y)));
            bars.Add(((x, y + 7), (x, y)));
        }
        // Zhuang Fangyi's grid: the dark lattice between neighbouring cells, against each of them.
        (int X, int Y)[] cells = [(1523, 1948), (1510, 1961), (1536, 1961), (1496, 1974), (1523, 1974), (1548, 1973), (1510, 1987), (1535, 1987), (1523, 2000)];
        var grid = new List<((double, double), (double, double))>();
        for (int i = 0; i < cells.Length; i++)
        for (int j = i + 1; j < cells.Length; j++)
        {
            var (a, b) = (cells[i], cells[j]);
            if (Math.Abs(a.X - b.X) > 14 || Math.Abs(a.Y - b.Y) > 14) continue;
            var middle = ((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0);
            grid.Add((middle, (a.X, a.Y)));
            grid.Add((middle, (b.X, b.Y)));
        }
        return new()
        {
            [OperatorCounters.HuntingArrow.Id] = [.. bars],
            [OperatorCounters.Sign.Id] = [.. bars],
            [OperatorCounters.Sunderblade.Id] = [.. grid],
        };
    }

    /// <summary>
    /// Each counter on slot 1's portrait, keyboard and mouse: where the anchor beside the HP bar
    /// lands (4K, bottom-left anchored) and how big the drawing is there; other slots are the same
    /// distance from their own portrait. Measured on the owner's four recordings at 4K (Si in slots
    /// 1 and 3, Laevatain in 2, Typhoeus and Zhuang Fangyi in 1): the drawing is about 0.7 the size
    /// (Si's badge 36 × 38 px against 53 × 52 beside the HP bar). Each value is the middle of the
    /// placements under which every labelled frame reads right (a sweep over x, y and size); the
    /// room either side is in the comment.
    /// </summary>
    internal static readonly Dictionary<string, (double X, double Y, double Size)> Placements = new()
    {
        // x 94.5-100.5, y 1940.5-1943.5 at this size; sizes 0.64-0.68.
        [OperatorCounters.SiStacks.Id] = (97.5, 1942, 0.68),
        // x 96.5-100.5, y 1940.5-1942.5; sizes 0.66-0.94 at this point.
        [OperatorCounters.MeltingFlame.Id] = (98.5, 1941.5, 0.74),
        // Typhoeus's arrows: x 85.5-103.5, y 1940.5-1945.5; his dots: x 94.5-99.5, y 1940.5-1944.5.
        [OperatorCounters.HuntingArrow.Id] = (97, 1942.5, 0.7),
        [OperatorCounters.Sign.Id] = (97, 1942.5, 0.7),
        // x 95.5-99.5, y 1940.5-1943.5; sizes 0.68-0.72.
        [OperatorCounters.Sunderblade.Id] = (97.5, 1942, 0.7),
        // Kay's icon (Fixtures/kay, her in slot 3): every 0.5 s with her controlled, the portrait read the same as
        // beside the HP bar (117 readings) for x 96-101, y 1941.5-1946 at this size; sizes 0.66-0.76.
        [OperatorCounters.KayWeapons.Id] = (98.5, 1943.5, 0.72),
        [OperatorCounters.KayHotEdgyNaives.Id] = (98.5, 1943.5, 0.72),
    };
}
