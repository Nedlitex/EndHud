using System.Text.Json;
using EndHud.Vision;
using EndHud.Vision.Operators;
using Xunit;

namespace EndHud.Vision.Tests;

/// <summary>
/// Kay's weapons and 热切 (<see cref="OperatorCounters.KayWeapons"/>, <see cref="OperatorCounters.KayHotEdgyNaives"/>):
/// one icon, read beside the HP bar while she's controlled and on her squad portrait while she isn't, on
/// frames of the owner's Kay recording labelled by eye (Fixtures/kay): right or unknown, never another number.
/// </summary>
public class KayCounterTests
{
    /// <param name="Place">"hp" beside the HP bar (Kay controlled), "portrait" on her portrait in slot 3.</param>
    /// <param name="Unreadable">Her battle skill's flash: the value or null, never another number.</param>
    private sealed record Label(string File, string Place, int? Active, bool InCombat, int? Weapons, int? HotEdgyNaives, bool Unreadable);

    private static readonly Label[] Labels = JsonSerializer.Deserialize<Label[]>(
        File.ReadAllText(CombatFrameTests.Fixture(Path.Combine("kay", "labels.json"))),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private const int KaySlot = 3;

    private static Label LabelOf(string file) => Labels.Single(l => l.File == file);

    private static Task<Frame> LoadAsync(string file) => ImageFile.LoadAsync(CombatFrameTests.Fixture(Path.Combine("kay", file)));

    public static TheoryData<string> HpFiles() => [.. Labels.Where(l => l.Place == "hp").Select(l => l.File)];

    public static TheoryData<string> PortraitFiles() => [.. Labels.Where(l => l.Place == "portrait").Select(l => l.File)];

    private static void AssertReads(Label label, int? weapons, int? hotEdgyNaives, string where)
    {
        if (label.Unreadable)
        {
            Assert.True(weapons is null || weapons == label.Weapons, $"{where}: weapons read {weapons}, shows {label.Weapons}");
            Assert.True(hotEdgyNaives is null || hotEdgyNaives == label.HotEdgyNaives, $"{where}: 热切 read {hotEdgyNaives}, shows {label.HotEdgyNaives}");
            return;
        }
        Assert.True((weapons, hotEdgyNaives) == (label.Weapons, label.HotEdgyNaives),
            $"{where}: read {weapons?.ToString() ?? "null"} weapons and {hotEdgyNaives?.ToString() ?? "null"} 热切, shows {label.Weapons?.ToString() ?? "nothing"} and {label.HotEdgyNaives?.ToString() ?? "nothing"}");
    }

    private static (int? Weapons, int? HotEdgyNaives) Of(IEnumerable<CounterReading> readings) =>
        (readings.Single(r => r.CounterId == OperatorCounters.KayWeapons.Id).Value, readings.Single(r => r.CounterId == OperatorCounters.KayHotEdgyNaives.Id).Value);

    [Theory]
    [MemberData(nameof(HpFiles))]
    public async Task Reads_her_weapons_and_hot_edgy_naives_beside_the_HP_bar(string file)
    {
        var (weapons, stacks) = Of(OperatorCounters.Read(await LoadAsync(file), "Kay"));

        AssertReads(LabelOf(file), weapons, stacks, file);
    }

    private static PartyState WithKay(PartyState state) => state with
    {
        Slots = state.Slots.Select(slot => slot.Number == KaySlot
            ? slot with { Operator = new OperatorMatch(new OperatorInfo("Kay", "Kay", "小刻", "Kay.png"), 1, true) }
            : slot with { Operator = new OperatorMatch(new OperatorInfo("no-counter", "no-counter", "no-counter", "no-counter.png"), 1, true) }).ToList(),
    };

    [Theory]
    [MemberData(nameof(PortraitFiles))]
    public async Task Reads_them_on_her_portrait_while_shes_switched_out(string file)
    {
        var label = LabelOf(file);
        var frame = await LoadAsync(file);
        var state = WithKay(await new PartyReader(new TextRecognizer()).ReadAsync(frame));
        Assert.Equal(label.Active, state.ActiveSlot);

        var readings = PortraitCounters.Read(frame, state);

        if (!label.InCombat)
        {
            Assert.Empty(readings); // out of combat no counter is drawn on a portrait
            return;
        }
        Assert.All(readings, r => Assert.Equal("Kay", r.OperatorId));
        var (weapons, stacks) = Of(readings);
        AssertReads(label, weapons, stacks, file);
    }

    [Fact]
    public void The_fixtures_cover_every_count_seen_and_screens_without_the_icon()
    {
        foreach (int n in new[] { 1, 2, 3 })
        {
            Assert.Contains(Labels, l => l.Place == "hp" && l.Weapons == n);
            Assert.Contains(Labels, l => l.Place == "portrait" && l.Weapons == n);
        }
        foreach (int n in new[] { 0, 1, 2 }) Assert.Contains(Labels, l => l.HotEdgyNaives == n && !l.Unreadable);
        Assert.Contains(Labels, l => l.Place == "hp" && l.Weapons is null);
        Assert.Contains(Labels, l => l.Unreadable);
    }

    public static TheoryData<string, string> ClearHpFilesOnScreens()
    {
        var data = new TheoryData<string, string>();
        foreach (var label in Labels.Where(l => l.Place == "hp" && l.Weapons is not null && !l.Unreadable))
            foreach (var screen in new[] { SimulatedScreen.Qhd, SimulatedScreen.FullHd, SimulatedScreen.Wuxga })
                data.Add(label.File, screen.Name);
        return data;
    }

    /// <summary>The same frames at other screen sizes (the recording is 4K): the same counts beside the HP bar.</summary>
    [Theory]
    [MemberData(nameof(ClearHpFilesOnScreens))]
    public async Task Reads_them_on_other_screen_sizes(string file, string screenName)
    {
        var frame = SimulatedScreen.Named(screenName).Render(await LoadAsync(file));

        var (weapons, stacks) = Of(OperatorCounters.Read(frame, "Kay"));

        AssertReads(LabelOf(file), weapons, stacks, $"{file} at {screenName}");
    }

    /// <summary>
    /// None of her weapons in hand: the icon is one dark triangle, every blade the triangle's own dark (never
    /// seen in the recording, where she held 1 to 3: made here from a frame with 3 by painting the blades the
    /// triangle's dark). It reads 0, where a black screen or dark scenery, which look the same at the blades,
    /// reads unknown (Fixtures/kay: the loading screen, kay-3s).
    /// </summary>
    [Fact]
    public async Task No_weapons_is_zero_on_the_icon_and_unknown_on_a_black_screen()
    {
        var frame = await LoadAsync("kay-45s.jpg");
        // The icon's area beside the HP bar (4K, as the frame is): every orange pixel painted the triangle's dark.
        for (int y = 1945; y < 2015; y++)
        for (int x = 1495; x < 1575; x++)
        {
            var (r, g, b) = frame.GetPixel(x, y);
            if (r < 150 || g < 90 || b > 140) continue; // only the blades' orange (and its antialiased edge)
            int i = (y * frame.Width + x) * 4;
            frame.Bgra[i] = 34; frame.Bgra[i + 1] = 30; frame.Bgra[i + 2] = 32;
        }

        Assert.Equal((0, 0), Of(OperatorCounters.Read(frame, "Kay")));
        Assert.Equal((null, null), Of(OperatorCounters.Read(await LoadAsync("kay-3s.jpg"), "Kay")));
    }

    public static TheoryData<string> OtherScreens() =>
    [
        .. Directory.GetFiles(CombatFrameTests.Fixture("battle-hud"), "*.jpg").Select(f => Path.Combine("battle-hud", Path.GetFileName(f))),
        .. Directory.GetFiles(CombatFrameTests.Fixture("counters"), "*.jpg").Select(f => Path.Combine("counters", Path.GetFileName(f))),
        .. Directory.GetFiles(CombatFrameTests.Fixture("si"), "*.jpg").Select(f => Path.Combine("si", Path.GetFileName(f))),
        .. Directory.GetFiles(CombatFrameTests.Fixture(""), "*.jpg").Select(Path.GetFileName)!,
    ];

    /// <summary>Other operators' HUDs (their counters in the same place), exploration, menus: no weapons or 热切 made up.</summary>
    [Theory]
    [MemberData(nameof(OtherScreens))]
    public async Task Other_screens_arent_read_as_her_icon(string file)
    {
        var frame = await ImageFile.LoadAsync(CombatFrameTests.Fixture(file));

        Assert.All(OperatorCounters.Read(frame, "Kay"), r => Assert.True(r.Value is null, $"{r.CounterId} read {r.Value}"));
    }

    /// <summary>
    /// Her icon read as another operator's counter (each reader beside the HP bar on her frames): never a count. Not
    /// Laevatain's flower, which has no outline that tells it from other drawings (a black screen reads as 0 flames);
    /// it is read only while Laevatain is the operator named in the slot.
    /// </summary>
    public static TheoryData<string> HpFilesWithTheIcon() => [.. Labels.Where(l => l.Place == "hp" && l.Weapons is not null).Select(l => l.File)];

    [Theory]
    [MemberData(nameof(HpFilesWithTheIcon))]
    public async Task Her_icon_isnt_read_as_another_operators_counter(string file)
    {
        var frame = await LoadAsync(file);

        foreach (string other in OperatorCounters.Definitions.Select(d => d.OperatorId).Distinct().Where(id => id is not "Kay" and not "Laevatain"))
            Assert.All(OperatorCounters.Read(frame, other), r => Assert.True(r.Value is null, $"{other}'s {r.CounterId} read {r.Value}"));
    }
}
