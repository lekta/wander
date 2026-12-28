using System.Buffers.Binary;
using System.Text;
using Wander.Core.Companions;
using Wander.Core.Imaging;
using Wander.Core.Preview;
using Wander.Core.Sfz;
using Wander.Core.Tests.Fakes;
using Xunit.Sdk;

namespace Wander.Core.Tests;

/// <summary>
/// The format readers against damaged input: a file from the internet, a
/// card pulled half-way through a write, a download cut short. One recipe
/// for every reader - a well-formed sample from the reader's own test
/// builders, then
/// <list type="bullet">
///   <item>cut at every length;</item>
///   <item>every 4-byte word replaced by 0, 1, 0x7FFFFFFF, 0x80000000 and 0xFFFFFFFF, in both byte orders;</item>
///   <item>1-8 random bytes spoiled (seeded).</item>
/// </list>
/// and three things asked of the reader each time: it answers "not a file
/// of mine" (null, or an exception that says so - <see cref="SaysBadFile"/>),
/// it answers soon, and it does not allocate out of proportion to the file.
/// <para>
/// An ordinary run samples the positions; <c>check.bat deep</c> takes all
/// of them. Deep nesting is not generated: the recipe does not make it
/// out of a flat sample. The two inputs that overflowed the stack (MP4
/// <c>wave</c> boxes and descriptors, FB2 elements - review of 2026-12-28)
/// are written out in <see cref="NestedWithoutEnd"/>; a new one of that
/// kind takes the whole test run with it, so it is added there after its fix.
/// </para>
/// </summary>
public class ReaderFuzzTests {
    /// <summary>Positions of each mutation kind taken in an ordinary run.</summary>
    private const int Sampled = 160;

    /// <summary>What one damaged file may cost above its own size.</summary>
    private const long MaxAllocated = 64L * 1024 * 1024;

    /// <summary>A whole sample's cases; a reader that never returns shows as this running out.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(60);

    private static readonly uint[] _words = { 0, 1, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF };


    // --- Media -----------------------------------------------------------

    [Fact]
    public void Mp4() {
        byte[] file = MediaProbeTests.Mp4.File("isom",
            MediaProbeTests.Mp4.Mvhd(timescale: 1000, duration: 10_010),
            MediaProbeTests.Mp4.VideoTrak(MediaProbeTests.Mp4.Hevc(width: 3840, height: 2160, depth: 10, transfer: 16), 3840, 2160,
                timescale: 24_000, delta: 1001, samples: 240, sampleSize: 50_000),
            MediaProbeTests.Mp4.AudioTrak(MediaProbeTests.Mp4.Mp4a(channels: 2, rate: 48_000, MediaProbeTests.Mp4.Esds(0x40, 0x29, 0xB0)), "rus", "Track"));

        Fuzz(file, bytes => MediaProbe.Read(new MemoryStream(bytes)));
    }

    [Fact]
    public void Matroska() {
        byte[] file = MediaProbeTests.Mkv.File("matroska",
            MediaProbeTests.Mkv.Info(scale: 1_000_000, duration: 5000, title: "Film"),
            MediaProbeTests.Mkv.Tracks(
                MediaProbeTests.Mkv.Track(1, 1, "V_MPEGH/ISO/HEVC",
                    MediaProbeTests.Mkv.E(0xE0, MediaProbeTests.Mkv.E(0xB0, MediaProbeTests.Mkv.U(1920)), MediaProbeTests.Mkv.E(0xBA, MediaProbeTests.Mkv.U(1080)))),
                MediaProbeTests.Mkv.Track(2, 2, "A_AC3",
                    MediaProbeTests.Mkv.E(0x22B59C, MediaProbeTests.Mkv.S("rus")),
                    MediaProbeTests.Mkv.E(0xE1, MediaProbeTests.Mkv.E(0xB5, MediaProbeTests.Mkv.F(48_000)), MediaProbeTests.Mkv.E(0x9F, MediaProbeTests.Mkv.U(6))))));

        Fuzz(file, bytes => MediaProbe.Read(new MemoryStream(bytes)));
    }

    [Fact]
    public void Avi() {
        byte[] file = MediaProbeTests.Avi.File(
            MediaProbeTests.Avi.Chunk("avih", MediaProbeTests.Avi.Le(40_000, 0, 0, 0, 250, 0, 2, 0, 640, 480)),
            MediaProbeTests.Avi.List("strl",
                MediaProbeTests.Avi.Chunk("strh", MediaProbeTests.Avi.Strh("vids", scale: 1, rate: 25, length: 250)),
                MediaProbeTests.Avi.Chunk("strf", MediaProbeTests.Avi.Bitmap(640, 480, "XVID"))),
            MediaProbeTests.Avi.List("strl",
                MediaProbeTests.Avi.Chunk("strh", MediaProbeTests.Avi.Strh("auds", scale: 1, rate: 44_100, length: 441_000)),
                MediaProbeTests.Avi.Chunk("strf", MediaProbeTests.Avi.Wave(0x55, channels: 2, rate: 44_100, bytesPerSecond: 16_000))));

        Fuzz(file, bytes => MediaProbe.Read(new MemoryStream(bytes)));
    }

    [Fact]
    public void OggVorbis() {
        byte[] file = AudioTagsTests.Ogg(
            44100L * 10,
            AudioTagsTests.VorbisHead(channels: 2, rate: 44100),
            AudioTagsTests.Concat(Encoding.ASCII.GetBytes("\u0003vorbis"), AudioTagsTests.Comments(("TITLE", "Flight"), ("ARTIST", "Bee")), new byte[] { 1 }));

        Fuzz(file, bytes => AudioTags.Read(new MemoryStream(bytes), ".ogg"));
    }

    [Fact]
    public void Wav() {
        byte[] file = Riff(
            Chunk("fmt ", Le16(1), Le16(2), Le32(44100), Le32(176400), Le16(4), Le16(16)),
            Chunk("LIST", Encoding.ASCII.GetBytes("INFO"), Chunk("INAM", Encoding.ASCII.GetBytes("Tone\0\0"))),
            Chunk("data", new byte[64]));

        Fuzz(file, bytes => {
            AudioTags.Read(new MemoryStream(bytes), ".wav");
            if (WavShape.ReadFormat(new MemoryStream(bytes)) is { } format) {
                WavShape.Read(new MemoryStream(bytes), format, CancellationToken.None);
            }
        });
    }


    // --- Documents -------------------------------------------------------

    [Fact]
    public void Xlsx() {
        byte[] file = SheetReaderTests.Xlsx(
            sheets: new[] { ("Data", "<dimension ref=\"A1:C3\"/><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c></row>" +
                "<row r=\"3\"><c r=\"B3\"><v>42</v></c><c r=\"C3\" t=\"inlineStr\"><is><t>inline</t></is></c></row>" +
                "</sheetData>") },
            shared: new[] { "<si><t>Name</t></si>", "<si><r><t>Price </t></r><r><t>each</t></r></si>" }).ToArray();

        Fuzz(file, bytes => SheetReader.Xlsx(new MemoryStream(bytes)));
    }

    [Fact]
    public void Ods() {
        byte[] file = SheetReaderTests.Ods(
            "<table:table table:name=\"Sheet1\">" +
            "<table:table-row><table:table-cell office:value-type=\"string\"><text:p>a<text:s text:c=\"2\"/>b</text:p></table:table-cell>" +
            "<table:table-cell table:number-columns-repeated=\"2\"/>" +
            "<table:table-cell office:value-type=\"float\" office:value=\"1.5\"><text:p>1,50</text:p></table:table-cell></table:table-row>" +
            "</table:table>").ToArray();

        Fuzz(file, bytes => SheetReader.Ods(new MemoryStream(bytes)));
    }

    [Fact]
    public void Fb2() {
        byte[] file = Encoding.UTF8.GetBytes(Fb2DocumentTests.Book(
            "<section><title><p>One</p></title><p>Text <emphasis>here</emphasis> and <a l:href='#n1'>a note</a>.</p></section>",
            binaries: "<binary id='cover.jpg' content-type='image/jpeg'>/9j/4AAQ</binary>"));

        Fuzz(file, bytes => {
            Fb2Document.Read(new MemoryStream(bytes));
            Fb2Document.ReadCover(new MemoryStream(bytes));
        });
    }

    [Fact]
    public void Sfz() {
        byte[] file = Encoding.Latin1.GetBytes(
            "// piano\r\n<control> default_path=smp/ #define $KEY 60\r\n<global> ampeg_release=0.3\r\n" +
            "<group> lokey=0 hikey=$KEY\r\n<region> sample=a.wav key=60 lovel=1 hivel=127 /* soft */\r\n#include \"parts/more.sfzh\"\r\n");

        Fuzz(file, bytes => SfzFile.Parse(bytes));
    }

    [Fact]
    public void Pp3() {
        byte[] file = Encoding.UTF8.GetBytes("[Version]\nAppVersion=5.9\n\n[General]\nRank=3\nColorLabel=2\nInTrash=false\n\n[Exposure]\nAuto=false\n");

        Fuzz(file, bytes => {
            Pp3Sidecar.Read(bytes);
            Pp3Sidecar.WithRank(bytes, 4);
            Pp3Sidecar.WithoutRank(bytes);
        });
    }


    // --- Pictures, models, programs -------------------------------------

    [Fact]
    public void Tga() {
        byte[] file = TgaDecoderTests.Tga(type: 10, depth: 32, width: 2, height: 2, descriptor: 0x28,
            new byte[] { 0x81, 1, 2, 3, 255, 0x01, 4, 5, 6, 255, 7, 8, 9, 255 });

        Fuzz(file, bytes => TgaDecoder.Decode(bytes));
    }

    [Fact]
    public void RatingInsideThePicture() {
        const string packet = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:Description xmlns:xmp='http://ns.adobe.com/xap/1.0/' xmp:Rating='4'/></x:xmpmeta>";
        foreach (byte[] file in new[] {
            EmbeddedRatingTests.Cr3(packet, exifRating: 3),
            EmbeddedRatingTests.Jpeg(packet, exifRating: 3),
            EmbeddedRatingTests.Tiff(little: true, rating: 2, xmp: packet),
            EmbeddedRatingTests.Tiff(little: false, rating: 2, xmp: null),
        }) {
            Fuzz(file, bytes => EmbeddedRating.Read(new MemoryStream(bytes)));
        }
    }

    [Fact]
    public void Font() {
        byte[] file = FontHeaderTests.Font(
            FontHeaderTests.Name(3, 1, 0x0409, 1, FontHeaderTests.Utf16("Family")),
            FontHeaderTests.Name(3, 1, 0x0409, 2, FontHeaderTests.Utf16("Regular")));

        Fuzz(file, bytes => {
            FontHeader.Read(new MemoryStream(bytes));
            FontHeader.FaceCount(new MemoryStream(bytes));
        });
    }

    [Fact]
    public void Pe() {
        byte[] file = PeHeaderTests.Pe(machine: 0x8664, wide: true, subsystem: 3, dll: false, clr: true);

        Fuzz(file, bytes => {
            PeHeader.Parse(bytes);
            PeHeader.Read(new MemoryStream(bytes));
        });
    }

    [Fact]
    public void Stl() {
        byte[] file = MeshFileTests.BinaryStl(MeshFileTests.Triangles(4));

        Fuzz(file, bytes => StlReader.Read(bytes));
    }

    [Fact]
    public void Ply() {
        byte[] file = Encoding.ASCII.GetBytes(
            "ply\nformat ascii 1.0\ncomment made by hand\nelement vertex 3\nproperty float x\nproperty float y\nproperty float z\n" +
            "element face 1\nproperty list uchar int vertex_indices\nend_header\n0 0 0\n1 0 0\n0 1 0\n3 0 1 2\n");

        Fuzz(file, bytes => PlyReader.Read(bytes));
    }

    [Fact]
    public void Fbx() {
        byte[] file = new FbxReaderTests.BinaryFbx(7400, false).Scene(upAxis: 1);

        Fuzz(file, bytes => FbxDocument.Parse(bytes));
    }


    // --- Nesting the file chooses ------------------------------------------

    [Fact]
    public void NestedWithoutEnd() {
        const int depth = 100_000;
        string tags = string.Concat(Enumerable.Repeat("<x>", depth)) + "deep" + string.Concat(Enumerable.Repeat("</x>", depth));
        var files = new (string What, byte[] Bytes, Action<byte[]> Read)[] {
            ("mp4: wave inside wave",
                MediaProbeTests.Mp4.File("M4A ", MediaProbeTests.Mp4.AudioTrak(
                    MediaProbeTests.Mp4.AudioEntry("mp4a", 2, 44_100, MediaProbeTests.Mp4.Waves(depth)), "und", null)),
                bytes => MediaProbe.Read(new MemoryStream(bytes))),
            ("mp4: descriptor inside descriptor",
                MediaProbeTests.Mp4.File("M4A ", MediaProbeTests.Mp4.AudioTrak(
                    MediaProbeTests.Mp4.AudioEntry("mp4a", 2, 44_100, MediaProbeTests.Mp4.EsDescriptors(depth)), "und", null)),
                bytes => MediaProbe.Read(new MemoryStream(bytes))),
            ("fb2: tags inside the title",
                Encoding.UTF8.GetBytes(Fb2DocumentTests.Book("<p>text</p>", $"<title-info><book-title>{tags}</book-title></title-info>")),
                bytes => Fb2Document.Read(new MemoryStream(bytes))),
            ("fb2: tags inside a picture",
                Encoding.UTF8.GetBytes(Fb2DocumentTests.Book("<p>text</p>", binaries: $"<binary id='a'>{tags}</binary>")),
                bytes => Fb2Document.Read(new MemoryStream(bytes))),
        };

        foreach (var (what, bytes, read) in files) {
            Judge(what, bytes, read, known: null);
        }
    }


    // --- What is asked of any bytes at all --------------------------------

    [Fact]
    public void TheProbes_TakeAnyBytes() {
        Trials.Run((random, size) => {
            byte[] bytes = new byte[random.Next(size * 64)];
            random.NextBytes(bytes);
            // Half the time a known signature in front: the branches behind it.
            // Ten bytes: the longest signature, six, at offset four.
            if (random.Chance(0.5) && bytes.Length >= 10) {
                random.Pick(new[] { "MZ", "PK\u0003\u0004", "RIFF", "GIF89a", "\u00FF\u00D8\u00FF", "%PDF", "\u00EF\u00BB\u00BF", "8BPS", "ftyp" })
                    .Select(c => (byte)c).ToArray().CopyTo(bytes, random.Chance(0.2) ? 4 : 0);
            }

            Judge("probe", bytes, input => {
                ContentSniffer.Extension(input);
                ContentSniffer.IsAnimatedWebp(input);
                ContentSniffer.IsAnimatedGif(new MemoryStream(input));
                TextProbe.LooksLikeText(input);
                EncodingProbe.Decode(input);
                PeHeader.Parse(input);
            }, known: null);
        });
    }


    // --- The recipe ------------------------------------------------------

    /// <param name="sample">A file the reader reads.</param>
    /// <param name="read">The reader, on a file that may be anything.</param>
    /// <param name="known">
    /// An exception type this reader is known to let out on bad input - a
    /// finding that waits for its fix, named at the call. Tolerated so the
    /// rest of what is asked stays asked; taken away with the fix.
    /// </param>
    /// <param name="memory">False leaves the allocation unjudged - for a reader with a finding about it, named at the call.</param>
    private static void Fuzz(byte[] sample, Action<byte[]> read, Type? known = null, bool memory = true) {
        // The sample itself reads: a recipe on a file the reader refuses
        // from the first byte would test the refusal and nothing else.
        read(sample);

        bool deep = Environment.GetEnvironmentVariable("WANDER_TRIALS") is { Length: > 0 };
        var cases = Cases(sample, deep ? int.MaxValue : Sampled);

        // On a thread of its own: a reader that never returns is then a
        // failure that names its input, not a run that stands still.
        string current = "";
        Exception? failure = null;
        var worker = new Thread(() => {
            try {
                foreach (var (what, bytes) in cases) {
                    current = what;
                    Judge(what, bytes, read, known, memory);
                }
            } catch (Exception ex) {
                failure = ex;
            }
        }) { IsBackground = true };
        worker.Start();
        if (!worker.Join(deep ? _patience * 10 : _patience)) {
            Assert.Fail($"the reader did not come back on: {current}");
        }
        if (failure is not null) {
            throw failure;
        }
    }

    private static void Judge(string what, byte[] bytes, Action<byte[]> read, Type? known, bool memory = true) {
        long before = GC.GetAllocatedBytesForCurrentThread();
        try {
            read(bytes);
        } catch (Exception ex) when (SaysBadFile(ex) || ex.GetType() == known) {
            // The file is bad and the reader said so.
        } catch (Exception ex) when (ex is not XunitException) {
            Assert.Fail($"{what}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(!memory || allocated <= MaxAllocated + bytes.Length,
            $"{what}: {allocated / (1024 * 1024)} MB allocated for a file of {bytes.Length} bytes");
    }

    /// <summary>
    /// "This is not a file I read" - what every caller of a reader catches.
    /// An index out of range, a null reference, a bad cast or an overflow
    /// say something else: a length taken from the file on trust.
    /// </summary>
    private static bool SaysBadFile(Exception ex) {
        return ex is IOException or InvalidDataException or FormatException or NotSupportedException
            or System.Xml.XmlException or System.Text.Json.JsonException;
    }

    private static IEnumerable<(string What, byte[] Bytes)> Cases(byte[] sample, int perKind) {
        // Cut at every length.
        foreach (int length in Positions(sample.Length, perKind)) {
            yield return ($"cut to {length} of {sample.Length} bytes", sample[..length]);
        }

        // Every word, the values a length or an offset breaks on.
        foreach (int at in Positions(Math.Max(0, sample.Length - 3), perKind / 2)) {
            foreach (uint word in _words) {
                foreach (bool little in new[] { true, false }) {
                    byte[] bytes = (byte[])sample.Clone();
                    if (little) {
                        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), word);
                    } else {
                        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at), word);
                    }

                    yield return ($"word at {at} = 0x{word:X8} ({(little ? "little" : "big")}-endian)", bytes);
                }
            }
        }

        // A few bytes spoiled.
        int spoils = perKind == int.MaxValue ? 5000 : perKind;
        for (int seed = 1; seed <= spoils; seed++) {
            var random = new Random(seed);
            byte[] bytes = (byte[])sample.Clone();
            int count = 1 + random.Next(8);
            for (int i = 0; i < count && bytes.Length > 0; i++) {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            yield return ($"{count} byte(s) spoiled, seed {seed}", bytes);
        }
    }

    /// <summary>All of 0..count-1, or <paramref name="take"/> of them spread evenly, ends included.</summary>
    private static IEnumerable<int> Positions(int count, int take) {
        if (count <= take) {
            for (int i = 0; i < count; i++) {
                yield return i;
            }

            yield break;
        }

        for (int i = 0; i < take; i++) {
            yield return (int)((long)i * (count - 1) / (take - 1));
        }
    }


    private static byte[] Riff(params byte[][] chunks) {
        byte[] body = chunks.SelectMany(c => c).ToArray();

        return Encoding.ASCII.GetBytes("RIFF").Concat(Le32(4 + body.Length)).Concat(Encoding.ASCII.GetBytes("WAVE")).Concat(body).ToArray();
    }

    private static byte[] Chunk(string id, params byte[][] parts) {
        byte[] body = parts.SelectMany(p => p).ToArray();

        return Encoding.ASCII.GetBytes(id).Concat(Le32(body.Length)).Concat(body).Concat(new byte[body.Length % 2]).ToArray();
    }

    private static byte[] Le16(int value) => BitConverter.GetBytes((ushort)value);

    private static byte[] Le32(int value) => BitConverter.GetBytes(value);
}
