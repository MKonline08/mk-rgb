using System.Drawing;
using MkRgb.App;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

/// <summary>
/// No real cooler is needed: these check, byte for byte, what would be sent. The expected bytes come from the notes
/// about each cooler, not from this code.
/// </summary>
public class CoolerTests
{
    sealed class Wire : IReports, IPipe
    {
        public readonly List<(string Way, byte[] Data)> Sent = [];
        public readonly Queue<byte[]> Answers = new();
        public Func<byte[], byte[]?>? Reply;
        public bool Closed;
        void Add(string way, ReadOnlySpan<byte> d) { Sent.Add((way, d.ToArray())); if (Reply?.Invoke(d.ToArray()) is { } r) Answers.Enqueue(r); }
        void IReports.Write(ReadOnlySpan<byte> report) => Add("report", report);
        void IReports.Feature(ReadOnlySpan<byte> report) => Add("feature", report);
        void IPipe.Write(ReadOnlyMemory<byte> data) => Add("pipe", data.Span);
        public byte[]? Read(int milliseconds) => Answers.TryDequeue(out var a) ? a : null;
        byte[]? IPipe.Read(int length, int milliseconds) => Read(milliseconds);
        public void Dispose() => Closed = true;
        public byte[][] Of(string way) => [.. Sent.Where(s => s.Way == way).Select(s => s.Data)];
    }
    static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", ""));
    static byte[] Data(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7 + i / 251 + 1))];
    static byte[] Message(int length, params (int At, byte Value)[] set) { var m = new byte[length]; foreach (var (at, v) in set) m[at] = v; return m; }
    static void Starts(string hex, byte[] data) => Assert.Equal(hex.Replace(" ", ""), Convert.ToHexString(data[..Hex(hex).Length]));

    [Theory]
    [InlineData(0, "02 05 00 00 00 00 F8 03", "02 05 00 01 04 00 A8 03")]
    [InlineData(1, "02 05 01 00 00 00 F8 03", "02 05 01 01 04 00 A8 03")]
    public void Corsair(byte kind, string first, string last)
    {
        var w = new Wire(); var data = Data(5000);
        using var s = new CorsairScreen(w, kind);
        s.Show(data);
        var sent = w.Of("report");
        Assert.Equal(5, sent.Length);
        Assert.All(sent, r => Assert.Equal(1024, r.Length));
        Starts(first, sent[0]); Starts(last, sent[4]);
        Assert.Equal(data, sent.SelectMany(r => r[8..(8 + r[6] + r[7] * 256)]));
        Assert.All(sent[4][(8 + 936)..], b => Assert.Equal(0, b));
        // A picture that fills its last message exactly must still be marked as finished.
        w.Sent.Clear(); s.Show(Data(1016 * 3));
        Assert.Equal([0, 0, 1], w.Of("report").Select(r => (int)r[3]));
        s.Leave();
        Assert.Equal(["031E0101", "031D0001"], w.Of("feature").Select(Convert.ToHexString));
    }
    [Fact]
    public void RyujinIII()
    {
        var w = new Wire { Reply = d => d is [0xEC, 0x82, ..] ? [0xEC, 2, 0, (byte)'A', (byte)'U'] : null }; var data = Data(230_400);
        using var s = new RyujinScreen(w, w, false);
        s.Show(data);
        Assert.Equal(["EC82", "EC5C10", "EC5120", "EC7F03008403"], w.Of("report").Select(Convert.ToHexString));
        var sent = w.Of("pipe");
        Assert.Equal(57, sent.Length);
        Assert.Equal(1024, sent[^1].Length);
        Assert.All(sent[..^1], p => Assert.Equal(4096, p.Length));
        Assert.Equal(data, sent.SelectMany(p => p));
        Assert.Equal("report", w.Sent[^1].Way); // It is shown after it arrived.
        Assert.Throws<ArgumentException>(() => s.Show(Data(5000)));
        for (var i = 0; i < 11; i++) s.Show(data);
        Assert.Equal(2, w.Of("report").Count(r => r is [0xEC, 0x51, ..])); // Every twelfth picture asks for the mode again.
        var before = w.Sent.Count; s.Leave(); Assert.Equal(before, w.Sent.Count);
    }
    [Fact]
    public void RyujinIIHearsAboutEachPictureFirst()
    {
        var w = new Wire { Reply = d => d is [0xEC, 0x82, ..] ? [0xEC, 2, 0] : null };
        using var s = new RyujinScreen(w, w, true);
        Assert.Equal(["EC82", "EC5120", "EC7F03008403"], w.Of("report").Select(Convert.ToHexString));
        s.Show(Data(230_400)); s.Show(Data(230_400));
        Assert.Equal(5, w.Of("report").Length);
        s.Leave();
        Assert.Equal("EC5114", Convert.ToHexString(w.Of("report")[^1]));
    }
    [Fact]
    public void ACoolerThatSaysNothingGetsNothing()
    {
        var w = new Wire();
        Assert.Throws<IOException>(() => new RyujinScreen(w, w, false));
        Assert.Throws<IOException>(() => new KrakenScreen(w, w, KrakenModel.Elite2024));
        Assert.Equal(["EC82", "1001"], w.Of("report").Select(Convert.ToHexString)); // Only the question.
        Assert.Empty(w.Of("pipe"));
    }
    static byte[]? Kraken(byte[] d, byte firmware = 2, byte mounted = 0) => d switch
    {
        [0x10, 1] => Message(64, (0, 0x11), (1, 1), (0x11, firmware)),
        [0x30, 1] => Message(64, (0, 0x31), (1, 1), (0x18, 80), (0x1A, mounted)),
        [0x36, var b, ..] => Message(64, (0, 0x37), (1, b), (14, 1)),
        _ => null
    };
    [Fact]
    public void KrakenElite2024()
    {
        var w = new Wire { Reply = d => Kraken(d, 1, 1) }; var data = Data(5000);
        using var s = new KrakenScreen(w, w, KrakenModel.Elite2024);
        Assert.Equal([270, 0], new[] { s.Angle(0), s.Angle(90) });
        w.Answers.Enqueue(Message(64, (0, 0x75), (1, 1))); // It also talks by itself.
        s.Show(data);
        Assert.Equal(["1001", "3001", "3601000108", "3602"], w.Of("report").Select(Convert.ToHexString));
        Assert.Equal(["12FA01E8ABCDEF98765432100800000088130000", Convert.ToHexString(data)], w.Of("pipe").Select(Convert.ToHexString));
        Assert.Equal("3602", Convert.ToHexString(w.Sent[^1].Data));
        s.Leave();
        Assert.Equal("38010200", Convert.ToHexString(w.Sent[^1].Data));
    }
    [Fact]
    public void KrakenElite2023TakesItInFivePieces()
    {
        var w = new Wire { Reply = d => Kraken(d) }; var data = Data(640 * 640 * 3);
        using var s = new KrakenScreen(w, w, KrakenModel.Elite2023);
        s.Show(data);
        var sent = w.Of("pipe");
        Starts("12 FA 01 E8 AB CD EF 98 76 54 32 10 09 00 00 00 00 C0 12 00", sent[0]);
        Assert.Equal([245760, 245760, 245760, 245760, 245760], sent[1..].Select(p => p.Length));
        Assert.Equal(data, sent[1..].SelectMany(p => p));
    }
    [Fact]
    public void TheSmallKrakenGetsItsFirstPictureTwice()
    {
        var w = new Wire { Reply = d => Kraken(d) }; var data = Data(115_200);
        using var s = new KrakenScreen(w, w, KrakenModel.Plus);
        s.Show(data); Assert.Equal(4, w.Of("pipe").Length);
        s.Show(data); Assert.Equal(6, w.Of("pipe").Length);
        Assert.Equal(ScreenFormat.Rgb565Swapped, s.Format);
    }
    [Fact]
    public void AnOldKrakenIsLeftAloneAndTheReasonIsSaid()
    {
        var w = new Wire { Reply = d => Kraken(d, 1) };
        Assert.Contains("firmware", Assert.Throws<ScreenRefused>(() => new KrakenScreen(w, w, KrakenModel.Kraken2023)).Message);
        Assert.Equal(["1001"], w.Of("report").Select(Convert.ToHexString));
    }
    [Fact]
    public void AKrakenThatStopsAnsweringIsToldToForgetThePicture()
    {
        var w = new Wire { Reply = d => d is [0x36, 2] ? null : Kraken(d) };
        using var s = new KrakenScreen(w, w, KrakenModel.Elite2024);
        Assert.Throws<IOException>(() => s.Show(Data(100)));
        Assert.Equal("3603", Convert.ToHexString(w.Sent[^1].Data));
    }
    [Fact]
    public void ThermalrightInShortMessages()
    {
        var w = new Wire { Reply = d => d[12] == 1 ? Message(512, (0, 0xDA), (1, 0xDB), (2, 0xDC), (3, 0xDD), (4, 0), (5, 68), (12, 1)) : null }; var data = Data(5000);
        using var s = new ThermalrightReports(w);
        Assert.Equal((1280, 480), s.Size);
        Starts("DA DB DC DD 00 00 00 00 00 00 00 00 01 00", w.Of("report")[0]);
        w.Sent.Clear(); s.Show(data);
        var sent = w.Of("report");
        Assert.Equal(10, sent.Length);
        Assert.All(sent, r => Assert.Equal(512, r.Length));
        Starts("DA DB DC DD 02 00 00 00 00 05 E0 01 02 00 00 00 88 13 00 00", sent[0]);
        Assert.Equal(data[4588..], sent[9][..412]);
        Assert.Equal(data, sent.SelectMany(r => r).Skip(20).Take(5000));
    }
    [Fact]
    public void OtherDevicesWithTheSameNumberAreNotUsed()
    {
        var w = new Wire { Reply = _ => Message(512, (0, 1), (5, 68), (12, 1)) };
        Assert.Throws<IOException>(() => new ThermalrightReports(w));
        w = new Wire { Reply = _ => Message(512, (0, 0xDA), (1, 0xDB), (2, 0xDC), (3, 0xDD), (4, 9), (5, 200), (12, 1)) };
        Assert.Contains("200-9", Assert.Throws<ScreenRefused>(() => new ThermalrightReports(w)).Message);
    }
    [Fact]
    public void ThermalrightWithAWideConnection()
    {
        var w = new Wire { Reply = d => d.Length == 64 && d[56] == 1 ? Message(1024, (24, 6)) : null }; var data = Data(5000);
        using var s = new ThermalrightPipe(w);
        Assert.Equal((480, 480), s.Size);
        Assert.Equal([180, 270], new[] { s.Angle(0), s.Angle(90) }); // This one is built in upside down.
        w.Sent.Clear(); s.Show(data);
        var sent = Assert.Single(w.Of("pipe"));
        Assert.Equal(5064, sent.Length);
        Starts("12 34 56 78 02 00 00 00 E0 01 00 00 E0 01 00 00 00 00 00 00 00 00 00 00", sent);
        Assert.Equal("0200000088130000", Convert.ToHexString(sent[56..64]));
        Assert.Equal(data, sent[64..]);
        w.Sent.Clear(); s.Show(Data(1024 - 64)); // A full last transfer needs an empty one behind it.
        Assert.Equal([1024, 0], w.Of("pipe").Select(p => p.Length));
    }
    [Theory]
    [InlineData("EC1A")] // pump and fan speed of an ASUS cooler
    [InlineData("EC5D01")]
    [InlineData("EC7F02")] // saves a file in it
    [InlineData("720100")] // pump speed of a Kraken
    [InlineData("3202")]
    [InlineData("0319")]
    public void NothingButPicturesCanBeSent(string bad)
    {
        var w = new Wire();
        var safe = new OnlyThese(w, [0xEC, 0x7F, 3], [0xEC, 0x51, 0x20], [0xEC, 0x5C, 0x10], [0x36, 1], [3, 0x1E]);
        Assert.Throws<InvalidOperationException>(() => safe.Write(Hex(bad)));
        Assert.Throws<InvalidOperationException>(() => safe.Feature(Hex(bad)));
        Assert.Empty(w.Sent);
    }
    [Fact]
    public void Q565ComesBackAsTheSamePicture()
    {
        const int width = 97, height = 61;
        var bgr = new byte[width * height * 3]; var random = new Random(1);
        for (var i = 0; i < bgr.Length; i++) bgr[i] = i < bgr.Length / 4 ? (byte)(20 + i % 3 * 9) : i < bgr.Length / 2 ? (byte)(i / 90 + i % 3 * 3) : (byte)random.Next(256);
        var packed = ScreenPixels.Pack(bgr, width, ScreenFormat.Q565);
        Starts("71 35 36 35 61 00 3D 00", packed);
        // Written from the description of the format, apart from the code that packs it.
        var seen = new int[64]; var last = 0; List<int> back = []; var at = 8;
        static int Hash(int v) => (v & 255) + (v >> 8) & 63;
        while (packed[at] != 0xFF)
        {
            int b = packed[at++], red = last >> 11, green = last >> 5 & 63, blue = last & 31;
            if (b == 0xFE) { last = packed[at] | packed[at + 1] << 8; at += 2; seen[Hash(last)] = last; back.Add(last); }
            else if (b >= 0xC0) back.AddRange(Enumerable.Repeat(last, (b & 63) + 1));
            else if (b < 0x40) back.Add(last = seen[b]);
            else if (b < 0x80) back.Add(last = (red + (b >> 4 & 3) - 2 & 31) << 11 | (green + (b >> 2 & 3) - 2 & 63) << 5 | blue + (b & 3) - 2 & 31);
            else
            {
                Assert.True(b < 0xA0);
                int step = (b & 31) - 16, next = packed[at++];
                last = (red + step + (next >> 4) - 8 & 31) << 11 | (green + step & 63) << 5 | blue + step + (next & 15) - 8 & 31;
                seen[Hash(last)] = last; back.Add(last);
            }
        }
        Assert.Equal(packed.Length - 1, at);
        Assert.Equal(Enumerable.Range(0, width * height).Select(i => bgr[i * 3 + 2] >> 3 << 11 | bgr[i * 3 + 1] >> 2 << 5 | bgr[i * 3] >> 3), back);
        Assert.True(ScreenPixels.Pack(new byte[640 * 640 * 3], 640, ScreenFormat.Q565).Length < 7000);
    }

    [Fact]
    public void TheListOfCoolersIsSound()
    {
        Assert.Equal(Coolers.All.Length, Coolers.All.Select(c => c.Id).Distinct().Count());
        Assert.All(Coolers.All, c => { Assert.Matches("^[0-9A-F]{4}:[0-9A-F]{4}$", c.Id); Assert.NotEmpty(c.Name); });
        // Every driver in the list exists. Without the cooler it finds nothing, and says so quietly.
        var plugged = UsbDevices.Present();
        foreach (var c in Coolers.All.Where(c => c.Screen?.Driver != null && !plugged.Contains(c.Id))) Assert.Null(ScreenLinks.Open(c));
    }
    static Device Light(string name, int type, params string[] zones) => new(name, name, "", Capability.Rgb, 1, [.. zones.Select((z, i) => new Zone(i.ToString(), z, i, 1, false, 1, 1))], "", true, type);
    [Fact]
    public void ACoolerIsFoundByItsNumberFirst()
    {
        Assert.Equal("ASUS ROG Ryujin III", Coolers.Find(["046D:C547", "0B05:1AA2"], [])!.Name);
        // A pump and its screen can be two devices. The screen is the one that matters.
        Assert.Equal("1B1C:0C39", Coolers.Find(["0416:7371", "1B1C:0C39"], [Light("Corsair Commander Core", 3)])!.Id);
        Assert.Null(Coolers.Find(["0B05:19AF", "1532:0527"], [Light("Razer Kraken V3", 8), Light("ASUS TUF GAMING B650-PLUS WIFI", 0), Light("Gigabyte AORUS XTREME WATERFORCE X", 2)]));
    }
    [Theory]
    [InlineData("Corsair Hydro H100i Pro XT", true, "Corsair H100i Pro XT")]
    [InlineData("NZXT Kraken X3 Series RGB", true, "NZXT Kraken X3")]
    [InlineData("Lian Li GA II Trinity", true, "Lian Li GA II Trinity")]
    [InlineData("Corsair Commander Core", true, "Corsair")]
    [InlineData("AMD Wraith Prism", false, "AMD Wraith Prism")]
    public void ACoolerIsAlsoFoundByTheNameOfItsLights(string name, bool liquid, string shown)
    {
        var c = Coolers.Find([], [Light(name, 3)])!;
        Assert.Equal((liquid, shown, "", null), (c.Liquid, c.Name, c.Id, c.Screen));
    }
    [Theory]
    [InlineData("Corsair Commander Core XT")]
    [InlineData("NZXT Smart Device V2")]
    [InlineData("Cooler Master ARGB Gen 2 A1")]
    public void AFanBoxIsNoCooler(string name) => Assert.Null(Coolers.Find([], [Light(name, 3, "Channel 1")]));

    [Fact]
    public void AScreenThatTellsItsSizeLaterGetsPicturesOfThatSize()
    {
        var facts = new ScreenFacts(50, 50, 10, 10, DateTime.Now, false, new float[Signals.Bands], 0);
        PretendScreen? link = null; var changes = 0;
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => facts, c => link = new(c.Screen!) { Size = (400, 100) });
        screens.Changed += () => changes++;
        var cooler = new Cooler("0416:5302", "Test", true, new(480, 480, false, "test"));
        screens.Show(new(cooler, new() { Look = "reactor", Turn = 90 }, ["#FF0000"], null, false));
        Assert.True(SpinWait.SpinUntil(() => link?.Shown > 0, 4000));
        using var b = new Bitmap(new MemoryStream(link!.Last));
        Assert.Equal((400, 100), (b.Width, b.Height));
        Assert.Equal(new("0416:5302", 400, 100), screens.Real);
        Assert.Equal(1, changes);
    }
    sealed class Moody : IScreenLink
    {
        public int Tries; public bool Good, Closed;
        public ScreenFormat Format => ScreenFormat.Jpeg;
        public (int Width, int Height) Size => (100, 100);
        public int MaxFps => 30;
        public double Repeat => 1;
        public void Show(byte[] picture) { Tries++; if (!Good) throw Tries % 2 == 0 ? new ArgumentException() : new TimeoutException(); }
        public void Leave() => throw new IOException();
        public void Dispose() => Closed = true;
    }
    [Fact]
    public void ACoolerThatStopsWorkingIsConnectedAgain()
    {
        var facts = new ScreenFacts(50, 50, 10, 10, DateTime.Now, false, new float[Signals.Bands], 0);
        List<Moody> links = [];
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => facts, _ => { links.Add(new() { Good = links.Count > 0 }); return links[^1]; });
        var cooler = new Cooler("a", "Test", true, new(100, 100, true, "test"));
        screens.Show(new(cooler, new() { Look = "reactor" }, ["#FF0000"], null, false));
        Assert.True(SpinWait.SpinUntil(() => screens.Problem != null, 3000));
        Assert.True(SpinWait.SpinUntil(() => links[0].Closed, 1000));
        Assert.True(SpinWait.SpinUntil(() => links.Count == 2 && links[1].Tries > 3 && screens.Problem is null, 6000));
        screens.Show(new(cooler, new(), [], null, false));
        Assert.True(SpinWait.SpinUntil(() => links[1].Closed, 2000)); // Also when saying goodbye fails.
    }
    [Fact]
    public void AnotherLookShowsAtOnceAlsoWhenItHardlyEverMoves()
    {
        var facts = new ScreenFacts(50, 50, 10, 10, DateTime.Now, false, new float[Signals.Bands], 0); PretendScreen? link = null; var latest = -1;
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => facts, c => link = new(c.Screen!));
        static int Light(byte[] p) { using var b = new Bitmap(new MemoryStream(p)); return b.GetPixel(b.Width / 2, b.Height / 2).G; }
        screens.Picture += p => Volatile.Write(ref latest, Light(p)); screens.Watch(true, false);
        var cooler = new Cooler("1E71:3012", "Test", true, new(240, 240, true, "test")); List<double> slow = [];
        for (var n = 0; n < 12; n++)
        {
            // Changes come at any moment between two pictures.
            var off = n % 2 == 1; screens.Show(new(cooler, new() { Look = off ? "off" : "reactor" }, ["#FFFFFF"], null, false)); var w = System.Diagnostics.Stopwatch.StartNew();
            bool Right(int g) => g >= 0 && g < 40 == off; Assert.True(SpinWait.SpinUntil(() => Right(Volatile.Read(ref latest)) && link?.Shown > 0 && Right(Light(link.Last)), 4000)); if (n > 0) slow.Add(w.Elapsed.TotalSeconds); Thread.Sleep(130 + n * 17);
        }
        Assert.True(slow.Order().ElementAt(slow.Count / 2) < .3 && slow.Max() < .8, string.Join(" ", slow.Select(s => s.ToString("0.00"))));
    }
    [Fact]
    public void TheReasonACoolerIsRefusedIsShown()
    {
        var facts = new ScreenFacts(50, 50, 10, 10, DateTime.Now, false, new float[Signals.Bands], 0);
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => facts, _ => throw new ScreenRefused("Because."));
        screens.Show(new(new("a", "Test", true, new(480, 480, false, "test")), new() { Look = "reactor" }, [], null, false));
        Assert.True(SpinWait.SpinUntil(() => screens.Problem == "Because.", 3000));
    }
}
