using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Wander.Core.Preview;
using Wander.Core.Tests.Fakes;

namespace Wander.Core.Tests;

/// <summary>
/// FBX files built record by record, binary and text: one quad (two
/// triangles), its model moved, the model's parent scaled, a material on
/// it. What is tested is the record layout of both versions, the
/// deflated arrays, the negated last corner of each polygon, and the
/// chain of transforms.
/// </summary>
public class FbxReaderTests {
    [Theory]
    [InlineData(7400, false)]
    [InlineData(7500, false)]
    [InlineData(7400, true)]
    public void Binary_PlacesTheGeometryThroughItsModels(int version, bool deflate) {
        var file = new BinaryFbx(version, deflate).Scene(upAxis: 1);

        var mesh = MeshFile.Read(Temp("quad.fbx", file));

        Assert.NotNull(mesh);
        Assert.Equal(2, mesh!.TriangleCount);
        var part = Assert.Single(mesh.Parts);
        Assert.Equal(new MeshColor(1, 0, 0), part.Color);
        // Corner (1, 1, 0): scaled by the parent's 2 after the child's +10 on X.
        Assert.Contains(Corner(mesh, 22, 2, 0), Corners(mesh));
        Assert.Contains(Corner(mesh, 20, 0, 0), Corners(mesh));
    }

    [Fact]
    public void Binary_ZUp_IsTurnedToYUp() {
        var mesh = MeshFile.Read(Temp("zup.fbx", new BinaryFbx(7400, false).Scene(upAxis: 2)))!;

        // (22, 2, 0) with Z up lands at (22, 0, -2).
        Assert.Contains(Corner(mesh, 22, 0, -2), Corners(mesh));
    }

    [Fact]
    public void Text_ReadsTheSameScene() {
        const string text = "; FBX 7.4.0 project file\n" +
            "FBXHeaderExtension:  {\n  FBXVersion: 7400\n}\n" +
            "Objects:  {\n" +
            "  Geometry: 100, \"Geometry::Quad\", \"Mesh\" {\n" +
            "    Vertices: *12 {\n      a: 0,0,0,1,0,0,1,1,0,0,1,0\n    }\n" +
            "    PolygonVertexIndex: *4 {\n      a: 0,1,2,-4\n    }\n" +
            "  }\n" +
            "  Model: 200, \"Model::Quad\", \"Mesh\" {\n" +
            "    Properties70:  {\n      P: \"Lcl Translation\", \"Lcl Translation\", \"\", \"A\",10,0,0\n    }\n" +
            "  }\n" +
            "}\n" +
            "Connections:  {\n  C: \"OO\",100,200\n  C: \"OO\",200,0\n}\n";

        var mesh = MeshFile.Read(Temp("quad-text.fbx", Encoding.ASCII.GetBytes(text)));

        Assert.NotNull(mesh);
        Assert.Equal(2, mesh!.TriangleCount);
        Assert.Contains(Corner(mesh, 11, 1, 0), Corners(mesh));
    }

    [Theory]
    [InlineData(256, true)]
    [InlineData(257, false)]
    public void Binary_NestedPastTheLimit_IsNoModel_RatherThanAStackOverflow(int depth, bool read) {
        // Tens of thousands of levels fit in 100 KB of records and take the
        // process down; 257 is enough to see the limit hold.
        var file = new BinaryFbx(7400, false).Scene(upAxis: 1, chain: depth);

        var mesh = MeshFile.Read(Temp("deep.fbx", file));

        Assert.Equal(read, mesh is not null);
    }

    [Fact]
    public void Binary_CompressedArraysPastTheBudget_AreAMalformedFile() {
        // Audit 2026-11-18, V7: each array is bounded, their sum was not - a
        // dozen of 512 MB each is a few MB of zlib. The scene's packed arrays
        // unpack to 96 + 16 + 4 bytes.
        var file = new BinaryFbx(7400, true).Scene(upAxis: 1);

        Assert.Throws<FormatException>(() => FbxDocument.Parse(file, unpackBudget: 115));
        Assert.NotNull(FbxDocument.Parse(file, unpackBudget: 116));
        Assert.Equal(256L * 1024 * 1024, FbxDocument.MaxUnpacked);
    }

    [Fact]
    public void Vertices_PastTheBudget_AreNoModel() {
        // Review 2026-12-28, P1-6: the points are laid down for every model
        // a geometry is connected to, polygons or none.
        string path = Temp("quad.fbx", new BinaryFbx(7400, false).Scene(upAxis: 1));
        byte[] file = File.ReadAllBytes(path);

        Assert.NotNull(FbxReader.Read(file, new ModelTextures(path), new MeshBudget(vertices: 4)));
        Assert.Throws<ReadLimitException>(() => FbxReader.Read(file, new ModelTextures(path), new MeshBudget(vertices: 3)));
    }

    [Fact]
    public void Binary_RecordsThatEndInsideTheirOwnProperties_AreAMalformedFile() {
        // P1-7: eighteen bytes of record, one raw property that runs to the
        // end of the file, and the next record starting inside it: every
        // record kept its own copy of the rest of the file.
        const int records = 4000;
        var file = new List<byte>(Encoding.ASCII.GetBytes("Kaydara FBX Binary  "));
        file.AddRange(new byte[] { 0, 0x1A, 0 });
        file.AddRange(BitConverter.GetBytes(7400u));
        int length = file.Count + (records * 18);
        for (int i = 0; i < records; i++) {
            int at = file.Count;
            file.AddRange(BitConverter.GetBytes((uint)(at + 18)));      // the record's end
            file.AddRange(BitConverter.GetBytes(1u));                   // one property
            file.AddRange(BitConverter.GetBytes((uint)(length - at - 13)));
            file.Add(0);                                                // no name
            file.Add((byte)'R');
            file.AddRange(BitConverter.GetBytes(length - at - 18));     // ... as long as the rest of the file
        }

        Assert.Throws<FormatException>(() => Bounded.Run(() => FbxDocument.Parse(file.ToArray())));
    }

    [Theory]
    [InlineData(0, 64 * 1024 * 1024, 0)]        // not packed: the bytes must be there
    [InlineData(1, 16 * 1024 * 1024, 24)]       // packed: zlib does not unpack 24 bytes to 128 MB
    public void Binary_AnArrayLongerThanItsBytes_IsAMalformedFile_BeforeItIsAllocated(int encoding, int length, int stored) {
        // P2-5 and the generated inputs of 2026-12-28: 1.5 KB of file were
        // 128 MB of array before any check of it.
        var file = new List<byte>(Encoding.ASCII.GetBytes("Kaydara FBX Binary  "));
        file.AddRange(new byte[] { 0, 0x1A, 0 });
        file.AddRange(BitConverter.GetBytes(7400u));
        int end = file.Count + 13 + 1 + 12 + stored;
        file.AddRange(BitConverter.GetBytes((uint)end));
        file.AddRange(BitConverter.GetBytes(1u));
        file.AddRange(BitConverter.GetBytes((uint)(1 + 12 + stored)));
        file.Add(0);
        file.Add((byte)'d');
        file.AddRange(BitConverter.GetBytes(length));
        file.AddRange(BitConverter.GetBytes(encoding));
        file.AddRange(BitConverter.GetBytes(stored));
        file.AddRange(new byte[stored]);
        file.AddRange(new byte[13]);

        Assert.Throws<FormatException>(() => Bounded.Run(() => FbxDocument.Parse(file.ToArray()), megabytes: 8));
    }

    [Fact]
    public void Text_NestedPastTheLimit_IsNoModel() {
        const string scene = "; FBX 7.4.0 project file\n" +
            "Objects:  {\n" +
            "  Geometry: 100, \"Geometry::Quad\", \"Mesh\" {\n" +
            "    Vertices: *12 {\n      a: 0,0,0,1,0,0,1,1,0,0,1,0\n    }\n" +
            "    PolygonVertexIndex: *4 {\n      a: 0,1,2,-4\n    }\n" +
            "  }\n" +
            "  Model: 200, \"Model::Quad\", \"Mesh\" {\n  }\n" +
            "}\n" +
            "Connections:  {\n  C: \"OO\",100,200\n  C: \"OO\",200,0\n}\n";
        string deep = string.Concat(Enumerable.Repeat("Deep: {\n", 257)) + string.Concat(Enumerable.Repeat("}\n", 257));

        Assert.NotNull(MeshFile.Read(Temp("flat-text.fbx", Encoding.ASCII.GetBytes(scene))));
        Assert.Null(MeshFile.Read(Temp("deep-text.fbx", Encoding.ASCII.GetBytes(scene + deep))));
    }

    [Fact]
    public void CutShort_NeverThrows() {
        var whole = new BinaryFbx(7400, true).Scene(upAxis: 1);
        for (int cut = 0; cut < whole.Length; cut += 7) {
            string path = Temp("cut.fbx", whole[..cut]);

            Assert.Null(Record.Exception(() => MeshFile.Read(path)));
        }
    }


    [Fact]
    public void Binary_EmbeddedPicture_IsTheDiffuse_LaidByFlippedUvs() {
        byte[] picture = { 1, 2, 3, 4 };

        var mesh = MeshFile.Read(Temp("wood.fbx", new BinaryFbx(7400, true).Scene(upAxis: 1, picture)))!;

        var part = Assert.Single(mesh.Parts);
        Assert.Equal(picture, part.Texture!.Data);
        Assert.Equal("wood.png", part.Texture.Name);
        Assert.Equal(new MeshColor(1, 0, 0), part.Color);
        Assert.Equal(mesh.VertexCount * 2, mesh.TexCoords!.Length);
        // Corner (1, 1, 0) of the quad carries UV (1, 1): V counted from the top it is 0.
        int vertex = Corners(mesh).IndexOf((22, 2, 0));
        Assert.Equal((1f, 0f), (mesh.TexCoords[vertex * 2], mesh.TexCoords[(vertex * 2) + 1]));
    }

    [Fact]
    public void Text_PictureByAnotherMachinesPath_IsFoundBesideTheModel() {
        const string text = "; FBX 7.4.0 project file\n" +
            "FBXHeaderExtension:  {\n  FBXVersion: 7400\n}\n" +
            "Objects:  {\n" +
            "  Geometry: 100, \"Geometry::Quad\", \"Mesh\" {\n" +
            "    Vertices: *12 {\n      a: 0,0,0,1,0,0,1,1,0,0,1,0\n    }\n" +
            "    PolygonVertexIndex: *4 {\n      a: 0,1,2,-4\n    }\n" +
            "    LayerElementUV: 0 {\n" +
            "      MappingInformationType: \"ByPolygonVertex\"\n" +
            "      ReferenceInformationType: \"Direct\"\n" +
            "      UV: *8 {\n        a: 0,0,1,0,1,1,0,1\n      }\n" +
            "    }\n" +
            "  }\n" +
            "  Model: 200, \"Model::Quad\", \"Mesh\" {\n  }\n" +
            "  Material: 400, \"Material::Wood\", \"\" {\n  }\n" +
            "  Texture: 500, \"Texture::Wood\", \"\" {\n" +
            "    FileName: \"G:\\Shared drives\\Art\\Textures\\wood.png\"\n" +
            "  }\n" +
            "}\n" +
            "Connections:  {\n  C: \"OO\",100,200\n  C: \"OO\",200,0\n  C: \"OO\",400,200\n" +
            "  C: \"OP\",500,400, \"DiffuseColor\"\n}\n";
        string path = Temp("quad-text.fbx", Encoding.ASCII.GetBytes(text));
        string picture = Path.Combine(Path.GetDirectoryName(path)!, "wood.png");
        File.WriteAllBytes(picture, new byte[] { 1 });

        var mesh = MeshFile.Read(path)!;

        Assert.Equal(picture, Assert.Single(mesh.Parts).Texture!.File);
        Assert.Equal(8, mesh.TexCoords!.Length);
    }


    [Fact]
    public void Text_LinksBetweenProperties_AreSteppedOver() {
        // "PP" and "PO" start with a property's name where the others have an id.
        const string text = "; FBX 7.4.0 project file\n" +
            "FBXHeaderExtension:  {\n  FBXVersion: 7400\n}\n" +
            "Objects:  {\n" +
            "  Geometry: 100, \"Geometry::Quad\", \"Mesh\" {\n" +
            "    Vertices: *12 {\n      a: 0,0,0,1,0,0,1,1,0,0,1,0\n    }\n" +
            "    PolygonVertexIndex: *4 {\n      a: 0,1,2,-4\n    }\n" +
            "  }\n" +
            "  Model: 200, \"Model::Quad\", \"Mesh\" {\n  }\n" +
            "}\n" +
            "Connections:  {\n  C: \"OO\",100,200\n  C: \"OO\",200,0\n" +
            "  C: \"PP\",\"Constrained object (Child)\",300,\"Lcl Translation\",200\n}\n";

        var mesh = MeshFile.Read(Temp("rope.fbx", Encoding.ASCII.GetBytes(text)));

        Assert.Equal(2, mesh!.TriangleCount);
    }


    [Fact]
    public void Text_ConcavePolygon_LeavesItsCutOutEmpty() {
        // A plate with a notch, as a muzzle's half around the bore
        // (2026-11-27): fanned from its first corner, triangles covered the
        // notch and flickered against the faces behind it.
        const string text = "; FBX 7.4.0 project file\n" +
            "FBXHeaderExtension:  {\n  FBXVersion: 7400\n}\n" +
            "Objects:  {\n" +
            "  Geometry: 100, \"Geometry::Plate\", \"Mesh\" {\n" +
            "    Vertices: *24 {\n      a: 0,0,0,3,0,0,3,2,0,2,2,0,2,1,0,1,1,0,1,2,0,0,2,0\n    }\n" +
            "    PolygonVertexIndex: *8 {\n      a: 0,1,2,3,4,5,6,-8\n    }\n" +
            "  }\n" +
            "  Model: 200, \"Model::Plate\", \"Mesh\" {\n  }\n" +
            "}\n" +
            "Connections:  {\n  C: \"OO\",100,200\n  C: \"OO\",200,0\n}\n";

        var mesh = MeshFile.Read(Temp("notch.fbx", Encoding.ASCII.GetBytes(text)))!;

        Assert.Equal(6, mesh.TriangleCount);
        float area = 0;
        foreach (int[] t in mesh.Parts.SelectMany(p => p.Indices.Chunk(3))) {
            float ax = mesh.Positions[t[0] * 3], ay = mesh.Positions[t[0] * 3 + 1];
            float bx = mesh.Positions[t[1] * 3], by = mesh.Positions[t[1] * 3 + 1];
            float cx = mesh.Positions[t[2] * 3], cy = mesh.Positions[t[2] * 3 + 1];
            float signedArea = ((bx - ax) * (cy - ay) - (by - ay) * (cx - ax)) / 2;
            // The polygon's own winding: counter-clockwise, seen from +Z.
            Assert.True(signedArea > 0);
            area += signedArea;
            float mx = (ax + bx + cx) / 3, my = (ay + by + cy) / 3;
            Assert.False(mx > 1 && mx < 2 && my > 1, $"a triangle in the notch at ({mx}, {my})");
        }
        Assert.Equal(5, area, 3);
    }


    private static (float, float, float) Corner(MeshData mesh, float x, float y, float z) {
        return (x, y, z);
    }

    private static List<(float, float, float)> Corners(MeshData mesh) {
        var corners = new List<(float, float, float)>();
        for (int i = 0; i + 2 < mesh.Positions.Length; i += 3) {
            corners.Add((MathF.Round(mesh.Positions[i], 3), MathF.Round(mesh.Positions[i + 1], 3), MathF.Round(mesh.Positions[i + 2], 3) + 0f));
        }

        return corners;
    }

    private static string Temp(string name, byte[] bytes) {
        string dir = Path.Combine(Path.GetTempPath(), "wander-fbx-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);

        return path;
    }


    /// <summary>Binary FBX records: 32-bit offsets before 7500, 64-bit from it.</summary>
    internal sealed class BinaryFbx {
        private readonly int _version;
        private readonly bool _deflate;
        private readonly List<byte> _out = new();


        public BinaryFbx(int version, bool deflate) {
            _version = version;
            _deflate = deflate;
        }


        private bool Wide => _version >= 7500;


        /// <summary>
        /// A quad on geometry 100, model 200 moved +10 on X, its parent
        /// model 300 scaled by 2, material 400 red on the child. With a
        /// <paramref name="picture"/>: UVs on the quad, by corner through an
        /// index, texture 500 on the material's diffuse, its video 600
        /// embedding the bytes. With a <paramref name="chain"/>: a record that
        /// many levels deep after the rest, each holding the next.
        /// </summary>
        public byte[] Scene(int upAxis, byte[]? picture = null, int chain = 0) {
            _out.AddRange(Encoding.ASCII.GetBytes("Kaydara FBX Binary  "));
            _out.Add(0);
            _out.Add(0x1A);
            _out.Add(0);
            _out.AddRange(BitConverter.GetBytes((uint)_version));

            Node("GlobalSettings", Array.Empty<object>(), () => Node("Properties70", Array.Empty<object>(), () => {
                Node("P", new object[] { "UpAxis", "int", "Integer", "", upAxis });
            }));
            Node("Objects", Array.Empty<object>(), () => {
                Node("Geometry", new object[] { 100L, "Quad\0\u0001Geometry", "Mesh" }, () => {
                    Node("Vertices", new object[] { new double[] { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } });
                    Node("PolygonVertexIndex", new object[] { new[] { 0, 1, 2, -4 } });
                    Node("LayerElementMaterial", new object[] { 0 }, () => {
                        Node("MappingInformationType", new object[] { "AllSame" });
                        Node("Materials", new object[] { new[] { 0 } });
                    });
                    if (picture is not null) {
                        Node("LayerElementUV", new object[] { 0 }, () => {
                            Node("MappingInformationType", new object[] { "ByPolygonVertex" });
                            Node("ReferenceInformationType", new object[] { "IndexToDirect" });
                            Node("UV", new object[] { new double[] { 0, 0, 1, 0, 1, 1, 0, 1 } });
                            Node("UVIndex", new object[] { new[] { 0, 1, 2, 3 } });
                        });
                    }
                });
                if (picture is not null) {
                    Node("Texture", new object[] { 500L, "Wood\0\u0001Texture", "" }, () => {
                        Node("FileName", new object[] { @"G:\Elsewhere\wood.png" });
                        Node("RelativeFilename", new object[] { @"..\Elsewhere\wood.png" });
                    });
                    Node("Video", new object[] { 600L, "Wood\0\u0001Video", "Clip" }, () => {
                        Node("Content", new object[] { picture });
                    });
                }
                Node("Model", new object[] { 200L, "Child\0\u0001Model", "Mesh" }, () => Node("Properties70", Array.Empty<object>(), () => {
                    Node("P", new object[] { "Lcl Translation", "Lcl Translation", "", "A", 10.0, 0.0, 0.0 });
                }));
                Node("Model", new object[] { 300L, "Parent\0\u0001Model", "Null" }, () => Node("Properties70", Array.Empty<object>(), () => {
                    Node("P", new object[] { "Lcl Scaling", "Lcl Scaling", "", "A", 2.0, 2.0, 2.0 });
                }));
                Node("Material", new object[] { 400L, "Red\0\u0001Material", "" }, () => Node("Properties70", Array.Empty<object>(), () => {
                    Node("P", new object[] { "DiffuseColor", "Color", "", "A", 1.0, 0.0, 0.0 });
                }));
            });
            Node("Connections", Array.Empty<object>(), () => {
                Node("C", new object[] { "OO", 100L, 200L });
                Node("C", new object[] { "OO", 200L, 300L });
                Node("C", new object[] { "OO", 300L, 0L });
                Node("C", new object[] { "OO", 400L, 200L });
                if (picture is not null) {
                    Node("C", new object[] { "OP", 500L, 400L, "DiffuseColor" });
                    Node("C", new object[] { "OO", 600L, 500L });
                }
            });
            Chain(chain);
            End();
            // The footer a real file ends with: never read.
            _out.AddRange(new byte[160]);

            return _out.ToArray();
        }


        private void Node(string name, object[] properties, Action? children = null) {
            int start = _out.Count;
            int head = Wide ? 25 : 13;
            _out.AddRange(new byte[head]);
            _out.AddRange(Encoding.ASCII.GetBytes(name));
            int propertiesStart = _out.Count;
            foreach (var p in properties) {
                Property(p);
            }
            int propertiesLength = _out.Count - propertiesStart;
            if (children is not null) {
                children();
                End();
            }

            var span = new byte[head];
            if (Wide) {
                BinaryPrimitives.WriteUInt64LittleEndian(span, (ulong)_out.Count);
                BinaryPrimitives.WriteUInt64LittleEndian(span.AsSpan(8), (ulong)properties.Length);
                BinaryPrimitives.WriteUInt64LittleEndian(span.AsSpan(16), (ulong)propertiesLength);
                span[24] = (byte)name.Length;
            } else {
                BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)_out.Count);
                BinaryPrimitives.WriteUInt32LittleEndian(span.AsSpan(4), (uint)properties.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(span.AsSpan(8), (uint)propertiesLength);
                span[12] = (byte)name.Length;
            }
            for (int i = 0; i < head; i++) {
                _out[start + i] = span[i];
            }
        }

        private void End() {
            _out.AddRange(new byte[Wide ? 25 : 13]);
        }

        private void Chain(int depth) {
            if (depth > 0) {
                Node("Deep", Array.Empty<object>(), () => Chain(depth - 1));
            }
        }

        private void Property(object value) {
            switch (value) {
                case string s:
                    _out.Add((byte)'S');
                    _out.AddRange(BitConverter.GetBytes(Encoding.UTF8.GetByteCount(s)));
                    _out.AddRange(Encoding.UTF8.GetBytes(s));
                    break;

                case long l:
                    _out.Add((byte)'L');
                    _out.AddRange(BitConverter.GetBytes(l));
                    break;

                case int i:
                    _out.Add((byte)'I');
                    _out.AddRange(BitConverter.GetBytes(i));
                    break;

                case double d:
                    _out.Add((byte)'D');
                    _out.AddRange(BitConverter.GetBytes(d));
                    break;

                case byte[] raw:
                    _out.Add((byte)'R');
                    _out.AddRange(BitConverter.GetBytes(raw.Length));
                    _out.AddRange(raw);
                    break;

                case double[] array:
                    Packed('d', array.Length, array.SelectMany(BitConverter.GetBytes).ToArray());
                    break;

                case int[] array:
                    Packed('i', array.Length, array.SelectMany(BitConverter.GetBytes).ToArray());
                    break;

                default:
                    throw new ArgumentException(value.GetType().Name);
            }
        }

        private void Packed(char type, int length, byte[] raw) {
            byte[] stored = raw;
            if (_deflate) {
                var packed = new MemoryStream();
                using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) {
                    zlib.Write(raw);
                }
                stored = packed.ToArray();
            }
            _out.Add((byte)type);
            _out.AddRange(BitConverter.GetBytes(length));
            _out.AddRange(BitConverter.GetBytes(_deflate ? 1 : 0));
            _out.AddRange(BitConverter.GetBytes(stored.Length));
            _out.AddRange(stored);
        }
    }
}
