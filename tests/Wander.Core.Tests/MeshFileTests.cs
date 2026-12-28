using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Wander.Core.Preview;
using Wander.Core.Tests.Fakes;

namespace Wander.Core.Tests;

/// <summary>
/// The models here are built in the test, one cube or one triangle at a
/// time, because what is under test is index arithmetic: one-based and
/// negative OBJ indices, glTF's two stacked byte offsets and its
/// column-major matrices, and the size test that tells a binary STL from a
/// text one that also begins with the word "solid".
/// </summary>
public class MeshFileTests {
    // --- STL --------------------------------------------------------------

    [Fact]
    public void Stl_Binary_ReadsEveryTriangle() {
        string path = Temp("cube.stl", BinaryStl(Triangles(12)));

        var mesh = MeshFile.Read(path);

        Assert.NotNull(mesh);
        Assert.Equal(12, mesh!.TriangleCount);
        Assert.Equal(36, mesh.VertexCount);
    }

    [Fact]
    public void Stl_Ascii_ReadsEveryTriangle() {
        var text = new StringBuilder("solid test\n");
        foreach (var (a, b, c) in Triangles(4)) {
            text.Append("  facet normal 0 0 1\n    outer loop\n");
            foreach (var v in new[] { a, b, c }) {
                text.Append(CultureInfo.InvariantCulture, $"      vertex {v.X} {v.Y} {v.Z}\n");
            }
            text.Append("    endloop\n  endfacet\n");
        }
        text.Append("endsolid test\n");

        var mesh = MeshFile.Read(Temp("ascii.stl", Encoding.ASCII.GetBytes(text.ToString())));

        Assert.Equal(4, mesh!.TriangleCount);
    }

    [Fact]
    public void Stl_BinaryWhoseHeaderStartsWithSolid_IsStillReadAsBinary() {
        // The trap the format is famous for: exporters write their name
        // into the 80-byte header, and plenty of them start it with
        // "solid". Only the size arithmetic tells the two apart.
        byte[] binary = BinaryStl(Triangles(3));
        Encoding.ASCII.GetBytes("solid exported by something").CopyTo(binary, 0);

        var mesh = MeshFile.Read(Temp("tricky.stl", binary));

        Assert.Equal(3, mesh!.TriangleCount);
    }

    [Fact]
    public void Stl_TruncatedMidFacet_DropsThePartialTriangle() {
        string text = "solid t\nfacet normal 0 0 1\nouter loop\n"
            + "vertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\n"
            + "facet normal 0 0 1\nouter loop\nvertex 2 0 0\nvertex 3 0 0\n";

        var mesh = MeshFile.Read(Temp("cut.stl", Encoding.ASCII.GetBytes(text)));

        Assert.Equal(1, mesh!.TriangleCount);
    }

    [Fact]
    public void Stl_Garbage_IsNoPreviewRatherThanAThrow() {
        var noise = new byte[2048];
        new Random(11).NextBytes(noise);

        Assert.Null(Record.Exception(() => MeshFile.Read(Temp("noise.stl", noise))));
    }


    // --- OBJ --------------------------------------------------------------

    [Fact]
    public void Obj_ReadsVerticesAndFaces() {
        string obj = """
            # a square, as two triangles
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
            f 1 2 3
            f 1 3 4
            """;

        var mesh = MeshFile.Read(Temp("square.obj", Encoding.UTF8.GetBytes(obj)));

        Assert.Equal(4, mesh!.VertexCount);
        Assert.Equal(2, mesh.TriangleCount);
        Assert.Equal(new[] { 0, 1, 2, 0, 2, 3 }, Assert.Single(mesh.Parts).Indices);
    }

    [Fact]
    public void Obj_QuadFace_IsFannedIntoTriangles() {
        string obj = "v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nf 1 2 3 4\n";

        var mesh = MeshFile.Read(Temp("quad.obj", Encoding.UTF8.GetBytes(obj)));

        Assert.Equal(2, mesh!.TriangleCount);
    }

    [Fact]
    public void Obj_NegativeIndices_CountBackFromTheNewestVertex() {
        // How streaming exporters write faces: -1 is the vertex just
        // emitted, not vertex one.
        string obj = "v 0 0 0\nv 1 0 0\nv 0 1 0\nf -3 -2 -1\n";

        var mesh = MeshFile.Read(Temp("negative.obj", Encoding.UTF8.GetBytes(obj)));

        Assert.Equal(new[] { 0, 1, 2 }, Assert.Single(mesh!.Parts).Indices);
    }

    [Fact]
    public void Obj_FaceWithTextureAndNormalIndices_UsesOnlyTheVertex() {
        string obj = "v 0 0 0\nv 1 0 0\nv 0 1 0\n"
            + "vt 0 0\nvn 0 0 1\n"
            + "f 1/1/1 2//1 3/1\n";

        var mesh = MeshFile.Read(Temp("slashes.obj", Encoding.UTF8.GetBytes(obj)));

        Assert.Equal(new[] { 0, 1, 2 }, Assert.Single(mesh!.Parts).Indices);
    }

    [Fact]
    public void Obj_FaceReferencingAVertexThatIsNotThere_IsSkipped() {
        string obj = "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 99\nf 1 2 3\n";

        var mesh = MeshFile.Read(Temp("bogus.obj", Encoding.UTF8.GetBytes(obj)));

        Assert.Equal(1, mesh!.TriangleCount);
    }


    // --- OBJ materials -----------------------------------------------------

    [Fact]
    public void Obj_SplitsByMaterialAndTakesTheDiffuseColour() {
        string dir = Scratch();
        File.WriteAllText(Path.Combine(dir, "paint.mtl"), """
            newmtl red
            Kd 1.0 0.0 0.0
            map_Kd not-loaded.png

            newmtl blue
            Kd 0.0 0.25 1.0
            """);
        string obj = "mtllib paint.mtl\n"
            + "v 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\n"
            + "usemtl red\nf 1 2 3\n"
            + "usemtl blue\nf 2 4 3\n";
        File.WriteAllText(Path.Combine(dir, "two.obj"), obj);

        var mesh = MeshFile.Read(Path.Combine(dir, "two.obj"));

        Assert.Equal(2, mesh!.Parts.Count);
        Assert.Equal(2, mesh.TriangleCount);
        // Positions are shared between the parts; only the index lists split.
        Assert.Equal(4, mesh.VertexCount);
        Assert.Equal(new MeshColor(1f, 0f, 0f), mesh.Parts[0].Color);
        Assert.Equal(new MeshColor(0f, 0.25f, 1f), mesh.Parts[1].Color);
    }

    [Fact]
    public void Obj_MaterialNamesAndLibrariesMayContainSpaces() {
        // Which is not a corner case: Blender writes both this way.
        string dir = Scratch();
        File.WriteAllText(Path.Combine(dir, "ABDN 5.mtl"), "newmtl ABDN 5 CON\nKd 0.8 0.7 0.6\n");
        File.WriteAllText(
            Path.Combine(dir, "ABDN 5.obj"),
            "mtllib ABDN 5.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl ABDN 5 CON\nf 1 2 3\n");

        var mesh = MeshFile.Read(Path.Combine(dir, "ABDN 5.obj"));

        Assert.Equal(new MeshColor(0.8f, 0.7f, 0.6f), Assert.Single(mesh!.Parts).Color);
    }

    [Fact]
    public void Obj_WithoutAMaterialLibrary_IsOneUncolouredPart() {
        string obj = "v 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl missing\nf 1 2 3\n";

        var part = Assert.Single(MeshFile.Read(Temp("plain.obj", Encoding.UTF8.GetBytes(obj)))!.Parts);

        Assert.Null(part.Color);
    }

    [Fact]
    public void Obj_MaterialLibraryOutsideTheFolder_IsNotOpened() {
        string dir = Scratch();
        File.WriteAllText(
            Path.Combine(dir, "escape.obj"),
            "mtllib ../../paint.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl red\nf 1 2 3\n");

        var part = Assert.Single(MeshFile.Read(Path.Combine(dir, "escape.obj"))!.Parts);

        Assert.Null(part.Color);
    }

    [Fact]
    public void Obj_MaterialUsedTwice_KeepsOnePart() {
        // Exporters interleave groups; a material coming back must not
        // start a second drawable for the same colour.
        string dir = Scratch();
        File.WriteAllText(Path.Combine(dir, "p.mtl"), "newmtl a\nKd 1 1 0\nnewmtl b\nKd 0 1 1\n");
        File.WriteAllText(
            Path.Combine(dir, "interleaved.obj"),
            "mtllib p.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\n"
            + "usemtl a\nf 1 2 3\nusemtl b\nf 2 4 3\nusemtl a\nf 1 3 4\n");

        var mesh = MeshFile.Read(Path.Combine(dir, "interleaved.obj"));

        Assert.Equal(2, mesh!.Parts.Count);
        Assert.Equal(6, mesh.Parts[0].Indices.Length);      // both "a" faces in one part
        Assert.Equal(3, mesh.Parts[1].Indices.Length);
    }


    // --- textures ---------------------------------------------------------

    [Fact]
    public void Obj_PictureFound_SplitsVerticesByUvAndFlipsV() {
        string dir = Scratch();
        File.WriteAllBytes(Path.Combine(dir, "wood grain.png"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(dir, "p.mtl"), "newmtl wood\nKd 0.8 0.8 0.8\nmap_Kd -bm 1.0 -s 1 1 1 wood grain.png\n");
        // Vertex 1 is used with two different UVs: it becomes two vertices.
        File.WriteAllText(
            Path.Combine(dir, "quad.obj"),
            "mtllib p.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\n"
            + "vt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nvt 0.5 0.25\n"
            + "usemtl wood\nf 1/1 2/2 3/3\nf 1/5 3/3 4/4\n");

        var mesh = MeshFile.Read(Path.Combine(dir, "quad.obj"))!;

        var part = Assert.Single(mesh.Parts);
        Assert.Equal(Path.Combine(dir, "wood grain.png"), part.Texture!.File);
        Assert.Equal(new MeshColor(0.8f, 0.8f, 0.8f), part.Color);
        Assert.Equal(5, mesh.VertexCount);
        Assert.Equal(new float[] { 0, 1, 1, 1, 1, 0, 0.5f, 0.75f, 0, 0 }, mesh.TexCoords);
        Assert.Equal(new[] { 0, 1, 2, 3, 2, 4 }, part.Indices);
    }

    [Fact]
    public void Obj_UvsWithoutAPicture_KeepTheSharedVertices() {
        string dir = Scratch();
        File.WriteAllText(Path.Combine(dir, "p.mtl"), "newmtl wood\nKd 1 0 0\nmap_Kd missing.png\n");
        File.WriteAllText(
            Path.Combine(dir, "quad.obj"),
            "mtllib p.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nvt 0 0\nvt 1 0\nvt 0.5 0.5\nusemtl wood\nf 1/1 2/2 3/3\nf 1/3 3/3 2/2\n");

        var mesh = MeshFile.Read(Path.Combine(dir, "quad.obj"))!;

        Assert.Null(mesh.TexCoords);
        Assert.Null(Assert.Single(mesh.Parts).Texture);
        Assert.Equal(3, mesh.VertexCount);
    }

    [Theory]
    [InlineData(@"G:\Shared drives\Art\Textures\wood.png", "textures")]
    [InlineData(@"..\textures\wood.png", @"..\textures")]
    [InlineData("wood.png", "")]
    public void Texture_IsLookedForWherePeoplePutThem(string reference, string folder) {
        string dir = Path.Combine(Scratch(), "model");
        string where = Path.GetFullPath(Path.Combine(dir, folder));
        Directory.CreateDirectory(where);
        File.WriteAllBytes(Path.Combine(where, "wood.png"), new byte[] { 1 });

        Assert.Equal(Path.Combine(where, "wood.png"), MeshFile.FindTexture(dir, reference)?.File);
    }

    [Theory]
    [InlineData(@"\\host\share\wood.png")]
    [InlineData("//host/share/wood.png")]
    [InlineData("https://host/wood.png")]
    public void Texture_OnAnotherHost_IsNotLookedFor(string reference) {
        // Not even by its bare name beside the model: the reference is not followed at all.
        string dir = Scratch();
        File.WriteAllBytes(Path.Combine(dir, "wood.png"), new byte[] { 1 });

        Assert.Null(MeshFile.FindTexture(dir, reference));
    }

    [Fact]
    public void Glb_BaseColorTexture_IsTheImageInItsBufferView() {
        byte[] picture = { 0x89, 0x50, 0x4E, 0x47 };

        var mesh = MeshFile.Read(Temp("tex.glb", TexturedGlb(picture)))!;

        var part = Assert.Single(mesh.Parts);
        Assert.Equal(picture, part.Texture!.Data);
        // glTF counts V from the top already: as stored.
        Assert.Equal(new float[] { 0, 1, 1, 1, 0, 0 }, mesh.TexCoords);
        Assert.Equal(3, mesh.VertexCount);
    }

    [Fact]
    public void Obj_WithoutALibrary_FindsThePictureByItsMaterialAndName() {
        // The sample that asked for this: the file's name differs by a letter, the other maps lie beside.
        string dir = Scratch();
        string textures = Path.Combine(dir, "textures");
        Directory.CreateDirectory(textures);
        foreach (string map in new[] { "BaseColor", "Normal", "Roughness", "Ambiant", "Metallic" }) {
            File.WriteAllBytes(Path.Combine(textures, $"Indu_table_Table_{map}.png"), new byte[] { 1 });
        }
        File.WriteAllText(
            Path.Combine(dir, "Indus_table.obj"),
            "mtllib Indus_table.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 0 1\nusemtl Table\nf 1/1 2/2 3/3\n");

        var mesh = MeshFile.Read(Path.Combine(dir, "Indus_table.obj"))!;

        Assert.Equal("Indu_table_Table_BaseColor.png", Assert.Single(mesh.Parts).Texture!.Name);
    }

    [Fact]
    public void Obj_WithoutUvs_LooksForNoPicture() {
        string dir = Scratch();
        File.WriteAllBytes(Path.Combine(dir, "wood_albedo.png"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(dir, "wood.obj"), "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");

        var mesh = MeshFile.Read(Path.Combine(dir, "wood.obj"))!;

        Assert.Null(Assert.Single(mesh.Parts).Texture);
        Assert.Null(mesh.TexCoords);
    }

    [Theory]
    [InlineData("Hero", "Hero_Albedo.png", new[] { "HeroHead_Albedo.png", "Hero_Albedo.png", "Hero_Normal.png" })]
    [InlineData("HeroHead", "HeroHead_Albedo.png", new[] { "HeroHead_Albedo.png", "Hero_Albedo.png" })]
    [InlineData("Wood", "wood.jpg", new[] { "wood.jpg", "wood_normal.jpg" })]
    [InlineData("Wood", "wood_d.tga", new[] { "wood_d.tga", "wood_n.tga", "wood_ao.tga" })]
    [InlineData("Whatever", "albedo.png", new[] { "albedo.png", "normal.png" })]
    public void Picture_IsChosenByItsWords(string material, string expected, string[] files) {
        string dir = Scratch();
        foreach (string file in files) {
            File.WriteAllBytes(Path.Combine(dir, file), new byte[] { 1 });
        }

        Assert.Equal(expected, new ModelTextures(Path.Combine(dir, "other model.fbx")).ForMaterial(material)?.Name);
    }

    [Theory]
    [InlineData("Chainsaw", new[] { "end col.jpg", "dirt_DH.jpg", "chainsaw_low_Nor_2.jpg" })]
    [InlineData("Wood", new[] { "sketch.png", "wood_sketch.png" })]
    [InlineData("Wood", new[] { "albedo.png", "basecolor.png" })]
    public void Picture_ThatDoesNotFit_IsNotTaken(string material, string[] files) {
        // A wrong picture is worse than the material's colour.
        string dir = Scratch();
        foreach (string file in files) {
            File.WriteAllBytes(Path.Combine(dir, file), new byte[] { 1 });
        }

        Assert.Null(new ModelTextures(Path.Combine(dir, "other model.fbx")).ForMaterial(material));
    }

    [Fact]
    public void FolderAbove_OnlyGivesWhatSaysItIsColour() {
        // The real layout: reference sheets lie next to the bakes, one level above the parts.
        string dir = Scratch();
        string parts = Path.Combine(dir, "parts");
        Directory.CreateDirectory(parts);
        File.WriteAllBytes(Path.Combine(dir, "glove.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(dir, "Hero_Albedo.png"), new byte[] { 1 });

        var textures = new ModelTextures(Path.Combine(parts, "Part.blend"));

        Assert.Null(textures.ForMaterial("Glove"));
        Assert.Equal("Hero_Albedo.png", textures.ForMaterial("Hero")?.Name);
    }

    [Fact]
    public void UnityMaterial_NamesThePictureByGuid_WhateverItsName() {
        string dir = Scratch();
        const string guid = "6ee8d510532468846a57850e22e24c55";
        File.WriteAllText(Path.Combine(dir, "Axe.mat"), $$"""
            %YAML 1.1
            Material:
              m_SavedProperties:
                m_TexEnvs:
                - _BumpMap:
                    m_Texture: {fileID: 2800000, guid: 0308e966ea926af45b68c3ae34cd023d, type: 3}
                - _BaseMap:
                    m_Texture: {fileID: 2800000, guid: {{guid}}, type: 3}
            """);
        File.WriteAllBytes(Path.Combine(dir, "paint_17.png"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(dir, "paint_17.png.meta"), $"fileFormatVersion: 2\nguid: {guid}\nTextureImporter:\n");
        File.WriteAllBytes(Path.Combine(dir, "Axe_Albedo.png"), new byte[] { 1 });

        Assert.Equal("paint_17.png", new ModelTextures(Path.Combine(dir, "Axe.fbx")).ForMaterial("Axe")?.Name);
    }

    [Fact]
    public void UnityMaterial_WithAnEmptySlot_LeavesItToTheNames() {
        string dir = Scratch();
        File.WriteAllText(Path.Combine(dir, "Axe.mat"), "Material:\n  m_TexEnvs:\n  - _BaseMap:\n      m_Texture: {fileID: 0}\n");
        File.WriteAllBytes(Path.Combine(dir, "Axe_Albedo.png"), new byte[] { 1 });

        Assert.Equal("Axe_Albedo.png", new ModelTextures(Path.Combine(dir, "Axe.fbx")).ForMaterial("Axe")?.Name);
    }


    // --- glTF -------------------------------------------------------------

    [Fact]
    public void Glb_ReadsPositionsAndIndices() {
        var mesh = MeshFile.Read(Temp("tri.glb", Glb(Triangle(), translation: null)));

        Assert.Equal(1, mesh!.TriangleCount);
        Assert.Equal(3, mesh.VertexCount);
    }

    [Fact]
    public void Glb_AppliesTheNodeTransform() {
        // The reason the scene graph is walked at all: glTF stores a mesh
        // in local space, and a preview that ignores the node transform
        // stacks every part on the origin.
        var moved = MeshFile.Read(Temp("moved.glb", Glb(Triangle(), translation: new[] { 10f, 0f, 0f })));

        var bounds = moved!.Bounds()!.Value;
        Assert.Equal(10, bounds.MinX, tolerance: 0.001);
        Assert.Equal(11, bounds.MaxX, tolerance: 0.001);
    }

    [Fact]
    public void Gltf_WithAnEmbeddedDataUri_IsRead() {
        // The .gltf half of the format: same JSON, the blob inlined as
        // base64 instead of living in a chunk.
        byte[] glb = Glb(Triangle(), translation: null);
        (string json, byte[] bin) = SplitGlb(glb);

        // Hangs the blob off the buffer as a data: URI, leaving the rest of
        // the JSON exactly as the GLB had it.
        int at = json.IndexOf("\"buffers\":[{", StringComparison.Ordinal);
        int close = json.IndexOf('}', at);
        string embedded = json[..close]
            + ",\"uri\":\"data:application/octet-stream;base64," + Convert.ToBase64String(bin) + "\""
            + json[close..];

        var mesh = MeshFile.Read(Temp("tri.gltf", Encoding.UTF8.GetBytes(embedded)));

        Assert.Equal(1, mesh!.TriangleCount);
    }

    [Fact]
    public void Glb_TakesTheMaterialBaseColour() {
        var mesh = MeshFile.Read(Temp("colour.glb", Glb(Triangle(), translation: null, baseColor: new[] { 0.2f, 0.4f, 0.6f })));

        var colour = Assert.Single(mesh!.Parts).Color;

        Assert.NotNull(colour);
        Assert.Equal(0.2f, colour!.Value.R, tolerance: 0.001f);
        Assert.Equal(0.6f, colour.Value.B, tolerance: 0.001f);
    }

    [Fact]
    public void Glb_WithoutAMaterial_IsUncoloured() {
        var mesh = MeshFile.Read(Temp("plain.glb", Glb(Triangle(), translation: null)));

        Assert.Null(Assert.Single(mesh!.Parts).Color);
    }

    [Fact]
    public void Gltf_NodeCycle_TerminatesInsteadOfRecursingForever() {
        // A hand-edited or broken file can point a child back at its
        // parent. In a preview pane that is a stack overflow, not a bad
        // picture.
        string json = """
            {"asset":{"version":"2.0"},
             "scenes":[{"nodes":[0]}],
             "nodes":[{"children":[1]},{"children":[0]}],
             "meshes":[]}
            """;

        Assert.Null(Record.Exception(() => MeshFile.Read(Temp("cycle.gltf", Encoding.UTF8.GetBytes(json)))));
    }

    [Fact]
    public void Gltf_NodesNestedPastTheLimit_AreNoModel_RatherThanAStackOverflow() {
        // A chain, not a cycle: "visited" lets it through, and ten thousand
        // links take the process down.
        string deep = TriangleGltfUnder(257);

        Assert.NotNull(MeshFile.Read(Temp("shallow.gltf", Encoding.UTF8.GetBytes(TriangleGltfUnder(1)))));
        Assert.Null(MeshFile.Read(Temp("deep.gltf", Encoding.UTF8.GetBytes(deep))));
    }

    [Fact]
    public void Gltf_AMeshUnderManyNodes_IsBuiltUpToTheBudget_AndNotAPointFurther() {
        // Review 2026-12-28, P1-5: an honest scene - a forest, a box of
        // bolts - is one mesh under a thousand nodes. Past the triangle
        // limit only the inner loop stopped: every further node still laid
        // its points down.
        string path = Temp("forest.gltf", Encoding.UTF8.GetBytes(TriangleGltfPlaced(10)));
        var textures = new ModelTextures(path);

        var whole = GltfReader.Read(path, textures, new MeshBudget(triangles: 10))!;
        var cut = GltfReader.Read(path, textures, new MeshBudget(triangles: 4))!;
        var fewPoints = GltfReader.Read(path, textures, new MeshBudget(vertices: 7))!;

        Assert.Equal((10, 30), (whole.TriangleCount, whole.VertexCount));
        Assert.Equal((4, 12), (cut.TriangleCount, cut.VertexCount));
        Assert.Equal((2, 6), (fewPoints.TriangleCount, fewPoints.VertexCount));
    }

    [Fact]
    public void Gltf_APrimitiveWhoseIndicesAreNotThere_LeavesNoPointsBehind() {
        string json = TriangleGltfPlaced(1).Replace(
            "\"primitives\":[{", "\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":7},{", StringComparison.Ordinal);

        var mesh = MeshFile.Read(Temp("holes.gltf", Encoding.UTF8.GetBytes(json)))!;

        Assert.Equal((1, 3), (mesh.TriangleCount, mesh.VertexCount));
    }

    [Fact]
    public void Gltf_CutShort_IsNoModel_NotAnException() {
        string whole = TriangleGltfUnder(1);

        Assert.Null(Record.Exception(() => MeshFile.Read(Temp("cut.gltf", Encoding.UTF8.GetBytes(whole[..(whole.Length / 2)])))));
    }

    [Fact]
    public void Gltf_AModeAsAString_IsNoModel_NotAnException() {
        string json = TriangleGltfUnder(1).Replace("\"indices\":1}", "\"indices\":1,\"mode\":\"4\"}", StringComparison.Ordinal);

        Assert.Null(Record.Exception(() => MeshFile.Read(Temp("mode.gltf", Encoding.UTF8.GetBytes(json)))));
    }

    [Fact]
    public void Gltf_BufferPointingOutsideItsFolder_IsNotFollowed() {
        string json = """
            {"asset":{"version":"2.0"},
             "buffers":[{"byteLength":36,"uri":"../../secrets.bin"}],
             "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0}}]}],
             "nodes":[{"mesh":0}],"scenes":[{"nodes":[0]}]}
            """;

        Assert.Null(MeshFile.Read(Temp("escape.gltf", Encoding.UTF8.GetBytes(json))));
    }


    // --- PLY --------------------------------------------------------------

    private const string PlyTriangle =
        "element vertex 3\nproperty float x\nproperty float y\nproperty float z\n" +
        "element face 1\nproperty list uchar int vertex_indices\nend_header\n0 0 0\n1 0 0\n0 1 0\n3 0 1 2\n";

    [Fact]
    public void Ply_AnElementWithoutProperties_HasNoRowsToWalk() {
        // Review 2026-12-28, P1-1: sixty bytes, and the loop over the rows
        // of an element that reads nothing never came to the end of the file.
        string empty = "ply\nformat ascii 1.0\nelement a 9223372036854775807\nend_header\n";
        string before = "ply\nformat ascii 1.0\nelement a 9223372036854775807\n" + PlyTriangle;

        Assert.Null(Bounded.Run(() => MeshFile.Read(Temp("empty.ply", Encoding.ASCII.GetBytes(empty)))));
        Assert.Equal(1, Bounded.Run(() => MeshFile.Read(Temp("before.ply", Encoding.ASCII.GetBytes(before))))!.TriangleCount);
    }

    [Fact]
    public void Ply_MoreRowsThanTheFileHasBytes_IsNoModel() {
        string ply = "ply\nformat ascii 1.0\n" + PlyTriangle.Replace("element face 1", "element face 9223372036854775807", StringComparison.Ordinal);

        Assert.Null(Bounded.Run(() => MeshFile.Read(Temp("long.ply", Encoding.ASCII.GetBytes(ply)))));
    }

    [Fact]
    public void Ply_VerticesPastTheBudget_AreNoModel() {
        byte[] ply = Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\n" + PlyTriangle);

        Assert.NotNull(PlyReader.Read(ply, new MeshBudget(vertices: 3)));
        Assert.Throws<ReadLimitException>(() => PlyReader.Read(ply, new MeshBudget(vertices: 2)));
    }


    // --- 3MF --------------------------------------------------------------

    private const string ThreeMfTriangle =
        "<object id='1'><mesh><vertices><vertex x='0' y='0' z='0'/><vertex x='1' y='0' z='0'/><vertex x='0' y='1' z='0'/></vertices>" +
        "<triangles><triangle v1='0' v2='1' v3='2'/></triangles></mesh></object>";

    [Fact]
    public void ThreeMf_AnObjectPlacedTwice_IsTwoCopies() {
        var mesh = ThreeMfReader.Read(ThreeMf(ThreeMfTriangle +
            "<object id='2'><components><component objectid='1'/><component objectid='1' transform='1 0 0 0 1 0 0 0 1 5 0 0'/></components></object>",
            "<item objectid='2'/>"))!;

        Assert.Equal(2, mesh.TriangleCount);
        Assert.Equal(6, mesh.VertexCount);
        Assert.Contains(6f, mesh.Positions);
    }

    [Fact]
    public void ThreeMf_AnObjectOfItself_IsNoModel_NotBillionsOfPlacements() {
        // Review 2026-12-28, P1-2: sixteen levels were allowed, the number
        // of placements was not counted - four references make 4^16 of them.
        string self = string.Concat(Enumerable.Repeat("<component objectid='1'/>", 4));
        var file = ThreeMf($"<object id='1'><components>{self}</components></object>", "<item objectid='1'/>");

        Assert.Throws<ReadLimitException>(() => Bounded.Run(() => ThreeMfReader.Read(file)));
    }

    [Fact]
    public void ThreeMf_PlacementsAndVertices_AreCounted() {
        // A mesh none of whose triangles holds is points only: the triangle
        // limit never saw it (P1-6).
        string points = ThreeMfTriangle.Replace("v3='2'", "v3='7'", StringComparison.Ordinal);
        string four = string.Concat(Enumerable.Repeat("<item objectid='1'/>", 4));

        Assert.NotNull(ThreeMfReader.Read(ThreeMf(ThreeMfTriangle, four), new MeshBudget(vertices: 12, placements: 4)));
        Assert.Throws<ReadLimitException>(() => ThreeMfReader.Read(ThreeMf(ThreeMfTriangle, four), new MeshBudget(placements: 3)));
        Assert.Throws<ReadLimitException>(() => ThreeMfReader.Read(ThreeMf(points, four), new MeshBudget(vertices: 11)));
        // Corners past the points add nothing and are walked all the same,
        // and so is a reference to an object that is not there.
        Assert.Throws<ReadLimitException>(() => ThreeMfReader.Read(ThreeMf(points, four), new MeshBudget(steps: 15)));
        Assert.Throws<ReadLimitException>(() => ThreeMfReader.Read(
            ThreeMf(ThreeMfTriangle, string.Concat(Enumerable.Repeat("<item objectid='9'/>", 4))), new MeshBudget(placements: 3)));
    }

    [Fact]
    public void ThreeMf_RelationshipsPastTheLimit_AreNoModel() {
        // P1-10: one attribute of a package's .rels unpacks to a gigabyte.
        string rels = "<Relationships><Relationship Type='x' Target='" + new string('a', 5_000_000) + "'/></Relationships>";
        var file = ThreeMf(ThreeMfTriangle, "<item objectid='1'/>", rels);

        Assert.Throws<System.Xml.XmlException>(() => Bounded.Run(() => ThreeMfReader.Read(file)));
    }

    private static MemoryStream ThreeMf(string resources, string build, string? rels = null) {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true)) {
            void Entry(string name, string text) {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }

            Entry("3D/3dmodel.model",
                "<model xmlns='http://schemas.microsoft.com/3dmanufacturing/core/2015/02'>" +
                $"<resources>{resources}</resources><build>{build}</build></model>");
            if (rels is not null) {
                Entry("_rels/.rels", rels);
            }
        }
        stream.Position = 0;

        return stream;
    }


    // --- routing ----------------------------------------------------------

    /// <summary>FBX joined on 2026-10-09 (decision: a simple reader of our own); Blender's files are not read.</summary>
    [Fact]
    public void TheModelExtensionsAreOurs() {
        Assert.True(MeshFile.IsMesh("thing.stl"));
        Assert.True(MeshFile.IsMesh("thing.OBJ"));
        Assert.True(MeshFile.IsMesh("thing.glb"));
        Assert.True(MeshFile.IsMesh("thing.gltf"));
        Assert.True(MeshFile.IsMesh("thing.ply"));
        Assert.True(MeshFile.IsMesh("thing.3mf"));
        Assert.True(MeshFile.IsMesh("thing.fbx"));
        Assert.True(MeshFile.IsMesh("thing.blend"));
        Assert.True(MeshFile.IsMesh("thing.blend1"));
        Assert.True(MeshFile.IsMesh("thing.BLEND32"));
        Assert.False(MeshFile.IsMesh("thing.blend33"));
        Assert.False(MeshFile.IsMesh("thing.dae"));
    }

    [Theory]
    [InlineData("hero.blend1", true)]
    [InlineData("hero.BLEND12", true)]
    [InlineData("hero.blend", false)]
    [InlineData("hero.blender", false)]
    [InlineData("hero.fbx", false)]
    public void BlenderBackups_AreToldFromTheModel(string name, bool backup) {
        Assert.Equal(backup, MeshFile.IsBackup(name));
    }

    [Fact]
    public void EmptyFile_IsNoPreview() {
        Assert.Null(MeshFile.Read(Temp("empty.stl", Array.Empty<byte>())));
    }

    [Fact]
    public void Bounds_DescribeTheBoxTheModelSitsIn() {
        string obj = "v -1 -2 -3\nv 4 5 6\nv 0 0 0\nf 1 2 3\n";

        var bounds = MeshFile.Read(Temp("bounds.obj", Encoding.UTF8.GetBytes(obj)))!.Bounds()!.Value;

        Assert.Equal(-1, bounds.MinX);
        Assert.Equal(6, bounds.MaxZ);
        Assert.Equal(9, bounds.LongestSide);
        Assert.Equal(1.5, bounds.CenterX, tolerance: 0.001);
    }


    // --- fixtures ---------------------------------------------------------

    /// <summary>A folder of its own, for the cases where files have to sit beside each other.</summary>
    private static string Scratch() {
        string dir = Path.Combine(Path.GetTempPath(), "wander-mesh-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        return dir;
    }

    private static string Temp(string name, byte[] bytes) {
        string dir = Path.Combine(Path.GetTempPath(), "wander-mesh-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);

        return path;
    }

    internal static List<((float X, float Y, float Z) A, (float X, float Y, float Z) B, (float X, float Y, float Z) C)>
        Triangles(int count) {
        var list = new List<((float, float, float), (float, float, float), (float, float, float))>();
        for (int i = 0; i < count; i++) {
            list.Add(((i, 0, 0), (i + 1f, 0, 0), (i, 1f, 0)));
        }

        return list;
    }

    internal static byte[] BinaryStl(
        List<((float X, float Y, float Z) A, (float X, float Y, float Z) B, (float X, float Y, float Z) C)> triangles) {
        var bytes = new byte[80 + 4 + (triangles.Count * 50)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), (uint)triangles.Count);

        int p = 84;
        foreach (var (a, b, c) in triangles) {
            p += 12;                                    // normal, left zero
            foreach (var v in new[] { a, b, c }) {
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(p), v.X);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(p + 4), v.Y);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(p + 8), v.Z);
                p += 12;
            }
            p += 2;
        }

        return bytes;
    }

    private static float[] Triangle() {
        return new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 };
    }

    /// <summary>
    /// A minimal but real GLB: header, JSON chunk, BIN chunk, positions as
    /// floats and indices as unsigned shorts.
    /// </summary>
    private static byte[] Glb(float[] positions, float[]? translation, float[]? baseColor = null) {
        var bin = new byte[(positions.Length * 4) + (3 * 2)];
        for (int i = 0; i < positions.Length; i++) {
            BinaryPrimitives.WriteSingleLittleEndian(bin.AsSpan(i * 4), positions[i]);
        }
        int indicesAt = positions.Length * 4;
        for (int i = 0; i < 3; i++) {
            BinaryPrimitives.WriteUInt16LittleEndian(bin.AsSpan(indicesAt + (i * 2)), (ushort)i);
        }

        string node = translation is null
            ? "{\"mesh\":0}"
            : "{\"mesh\":0,\"translation\":[" + string.Join(",",
                translation.Select(v => v.ToString(CultureInfo.InvariantCulture))) + "]}";

        string material = baseColor is null
            ? ""
            : ",\"materials\":[{\"pbrMetallicRoughness\":{\"baseColorFactor\":["
                + string.Join(",", baseColor.Select(v => v.ToString(CultureInfo.InvariantCulture))) + ",1]}}]";
        string primitive = baseColor is null
            ? "{\"attributes\":{\"POSITION\":0},\"indices\":1}"
            : "{\"attributes\":{\"POSITION\":0},\"indices\":1,\"material\":0}";

        string json = "{\"asset\":{\"version\":\"2.0\"},"
            + "\"scene\":0,\"scenes\":[{\"nodes\":[0]}],"
            + "\"nodes\":[" + node + "]" + material + ","
            + "\"meshes\":[{\"primitives\":[" + primitive + "]}],"
            + "\"accessors\":["
            + "{\"bufferView\":0,\"componentType\":5126,\"count\":" + (positions.Length / 3) + ",\"type\":\"VEC3\"},"
            + "{\"bufferView\":1,\"componentType\":5123,\"count\":3,\"type\":\"SCALAR\"}],"
            + "\"bufferViews\":["
            + "{\"buffer\":0,\"byteOffset\":0,\"byteLength\":" + indicesAt + "},"
            + "{\"buffer\":0,\"byteOffset\":" + indicesAt + ",\"byteLength\":6}],"
            + "\"buffers\":[{\"byteLength\":" + bin.Length + "}]}";

        byte[] jsonBytes = Pad(Encoding.UTF8.GetBytes(json), (byte)' ');
        byte[] binBytes = Pad(bin, 0);

        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write(0x46546C67u);                            // "glTF"
        w.Write(2u);
        w.Write((uint)(12 + 8 + jsonBytes.Length + 8 + binBytes.Length));
        w.Write((uint)jsonBytes.Length);
        w.Write(0x4E4F534Au);                            // "JSON"
        w.Write(jsonBytes);
        w.Write((uint)binBytes.Length);
        w.Write(0x004E4942u);                            // "BIN\0"
        w.Write(binBytes);
        w.Flush();

        return file.ToArray();
    }

    /// <summary>
    /// One triangle with <c>TEXCOORD_0</c> and a material whose
    /// <c>baseColorTexture</c> is <paramref name="picture"/>, in a buffer view
    /// of the BIN chunk. Unindexed: the points are the drawing order.
    /// </summary>
    private static byte[] TexturedGlb(byte[] picture) {
        float[] points = Triangle();
        float[] uvs = { 0, 1, 1, 1, 0, 0 };
        var bin = new byte[(points.Length * 4) + (uvs.Length * 4) + picture.Length];
        for (int i = 0; i < points.Length; i++) {
            BinaryPrimitives.WriteSingleLittleEndian(bin.AsSpan(i * 4), points[i]);
        }
        int uvAt = points.Length * 4;
        for (int i = 0; i < uvs.Length; i++) {
            BinaryPrimitives.WriteSingleLittleEndian(bin.AsSpan(uvAt + (i * 4)), uvs[i]);
        }
        int pictureAt = uvAt + (uvs.Length * 4);
        picture.CopyTo(bin, pictureAt);

        string json = "{\"asset\":{\"version\":\"2.0\"},"
            + "\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0}],"
            + "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0,\"TEXCOORD_0\":1},\"material\":0}]}],"
            + "\"materials\":[{\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":0}}}],"
            + "\"textures\":[{\"source\":0}],"
            + "\"images\":[{\"bufferView\":2,\"mimeType\":\"image/png\"}],"
            + "\"accessors\":["
            + "{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"},"
            + "{\"bufferView\":1,\"componentType\":5126,\"count\":3,\"type\":\"VEC2\"}],"
            + "\"bufferViews\":["
            + "{\"buffer\":0,\"byteOffset\":0,\"byteLength\":" + uvAt + "},"
            + "{\"buffer\":0,\"byteOffset\":" + uvAt + ",\"byteLength\":" + (uvs.Length * 4) + "},"
            + "{\"buffer\":0,\"byteOffset\":" + pictureAt + ",\"byteLength\":" + picture.Length + "}],"
            + "\"buffers\":[{\"byteLength\":" + bin.Length + "}]}";

        byte[] jsonBytes = Pad(Encoding.UTF8.GetBytes(json), (byte)' ');
        byte[] binBytes = Pad(bin, 0);

        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write(0x46546C67u);                            // "glTF"
        w.Write(2u);
        w.Write((uint)(12 + 8 + jsonBytes.Length + 8 + binBytes.Length));
        w.Write((uint)jsonBytes.Length);
        w.Write(0x4E4F534Au);                            // "JSON"
        w.Write(jsonBytes);
        w.Write((uint)binBytes.Length);
        w.Write(0x004E4942u);                            // "BIN\0"
        w.Write(binBytes);
        w.Flush();

        return file.ToArray();
    }

    /// <summary>Pulls the two chunks back out, so the .gltf test can reuse the same JSON.</summary>
    /// <summary>
    /// The triangle as a <c>.gltf</c>, its blob a data: URI, its mesh on the
    /// last of <paramref name="depth"/> nodes, each the only child of the one before.
    /// </summary>
    private static string TriangleGltfUnder(int depth) {
        (string json, byte[] bin) = SplitGlb(Glb(Triangle(), translation: null));
        var nodes = Enumerable.Range(0, depth)
            .Select(i => i < depth - 1 ? "{\"children\":[" + (i + 1) + "]}" : "{\"mesh\":0}");
        json = json.Replace("\"nodes\":[{\"mesh\":0}]", "\"nodes\":[" + string.Join(",", nodes) + "]", StringComparison.Ordinal);

        int at = json.IndexOf("\"buffers\":[{", StringComparison.Ordinal);
        int close = json.IndexOf('}', at);

        return json[..close]
            + ",\"uri\":\"data:application/octet-stream;base64," + Convert.ToBase64String(bin) + "\""
            + json[close..];
    }

    /// <summary>The triangle as a <c>.gltf</c>, its one mesh under <paramref name="times"/> nodes of the scene.</summary>
    private static string TriangleGltfPlaced(int times) {
        string all = string.Join(",", Enumerable.Range(0, times));

        return TriangleGltfUnder(1)
            .Replace("\"scenes\":[{\"nodes\":[0]}]", "\"scenes\":[{\"nodes\":[" + all + "]}]", StringComparison.Ordinal)
            .Replace("\"nodes\":[{\"mesh\":0}]", "\"nodes\":[" + string.Join(",", Enumerable.Repeat("{\"mesh\":0}", times)) + "]", StringComparison.Ordinal);
    }

    private static (string Json, byte[] Bin) SplitGlb(byte[] glb) {
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        string json = Encoding.UTF8.GetString(glb, 20, jsonLength).TrimEnd();
        int binAt = 20 + jsonLength;
        int binLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binAt));

        return (json, glb[(binAt + 8)..(binAt + 8 + binLength)]);
    }

    private static byte[] Pad(byte[] bytes, byte filler) {
        int padded = (bytes.Length + 3) & ~3;
        if (padded == bytes.Length) {
            return bytes;
        }

        var result = new byte[padded];
        bytes.CopyTo(result, 0);
        for (int i = bytes.Length; i < padded; i++) {
            result[i] = filler;
        }

        return result;
    }
}
