using System.Linq;
using ModularRender.Core.Settings;
using Xunit;

namespace ModularRender.Core.Tests.Settings;

public sealed class NativeFileDialogCommandBuilderTests
{
    [Fact]
    public void ParseGodotFilter_ExtractsPatternsDescriptionAndMimeTypes()
    {
        var parsed = NativeFileDialogCommandBuilder.ParseGodotFilter(
            "*.png, *.jpg, *.jpeg ; Image Files ; image/png, image/jpeg");

        Assert.NotNull(parsed);
        Assert.Equal(["*.png", "*.jpg", "*.jpeg"], parsed.Patterns);
        Assert.Equal("Image Files", parsed.Description);
        Assert.Equal(["image/png", "image/jpeg"], parsed.MimeTypes);
    }

    [Fact]
    public void ParseGodotFilter_DefaultsDescriptionWhenOmitted()
    {
        var parsed = NativeFileDialogCommandBuilder.ParseGodotFilter("*.glb, *.gltf");

        Assert.NotNull(parsed);
        Assert.Equal(["*.glb", "*.gltf"], parsed.Patterns);
        Assert.Equal("*.glb, *.gltf", parsed.Description);
        Assert.Empty(parsed.MimeTypes);
    }

    [Fact]
    public void NormalizeGodotFilters_TrimsDelimitersAndSkipsBlanks()
    {
        var normalized = NativeFileDialogCommandBuilder.NormalizeGodotFilters(
        [
            "  *.glb, *.gltf, *.vrm ; Characters (glTF / VRM) ",
            "   ",
            "*.png, *.jpg ; Images ; image/png, image/jpeg"
        ]);

        Assert.Equal(
        [
            "*.glb,*.gltf,*.vrm;Characters (glTF / VRM)",
            "*.png,*.jpg;Images;image/png,image/jpeg"
        ], normalized);
    }

    [Theory]
    [InlineData("niri", "niri", LinuxNativeDialogBackend.Zenity)]
    [InlineData("GNOME", "gnome", LinuxNativeDialogBackend.Zenity)]
    [InlineData("KDE", "plasma", LinuxNativeDialogBackend.KDialog)]
    [InlineData("", "plasmawayland", LinuxNativeDialogBackend.KDialog)]
    public void GetPreferredLinuxBackends_PrioritizesByDesktop(
        string xdgDesktop,
        string session,
        LinuxNativeDialogBackend expectedFirst)
    {
        var order = NativeFileDialogCommandBuilder.GetPreferredLinuxBackends(xdgDesktop, session);

        Assert.Equal(2, order.Count);
        Assert.Equal(expectedFirst, order[0]);
    }

    [Fact]
    public void BuildZenityArguments_OpenFileWithFiltersAndInitialDir_FormatsCorrectly()
    {
        var req = new NativeFileDialogRequest(
            Title: "Import Character",
            Mode: NativeFileDialogMode.OpenFile,
            Filters: ["*.glb, *.vrm ; Rigged | Characters"],
            InitialDirectory: "/home/user/models");

        var args = NativeFileDialogCommandBuilder.BuildZenityArguments(req);

        Assert.Contains("--file-selection", args);
        Assert.Contains("--title=Import Character", args);
        Assert.Contains("--filename=/home/user/models/", args);
        Assert.Contains("--file-filter=Rigged / Characters | *.glb *.GLB *.vrm *.VRM", args);
        Assert.Contains("--file-filter=All Files | *", args);
        Assert.DoesNotContain("--confirm-overwrite", args);
    }

    [Fact]
    public void BuildZenityArguments_OpenDir_UsesDirectoryFlagAndOmitsFilters()
    {
        var req = new NativeFileDialogRequest(
            Title: "Select Folder",
            Mode: NativeFileDialogMode.OpenDir,
            Filters: ["*.glb ; Should Be Ignored"],
            InitialDirectory: "/tmp/assets");

        var args = NativeFileDialogCommandBuilder.BuildZenityArguments(req);

        Assert.Contains("--file-selection", args);
        Assert.Contains("--directory", args);
        Assert.Contains("--filename=/tmp/assets/", args);
        Assert.DoesNotContain(args, a => a.StartsWith("--file-filter="));
    }

    [Fact]
    public void BuildZenityArguments_SaveFile_CombinesDirectoryAndSuggestedName()
    {
        var req = new NativeFileDialogRequest(
            Title: "Save Project",
            Mode: NativeFileDialogMode.SaveFile,
            Filters: ["*.mrender ; Modular Render Project"],
            InitialDirectory: "/home/user/projects",
            SuggestedFileName: "scene.mrender");

        var args = NativeFileDialogCommandBuilder.BuildZenityArguments(req);

        Assert.Contains("--save", args);
        Assert.Contains("--filename=/home/user/projects/scene.mrender", args);
    }

    [Fact]
    public void BuildZenityArguments_OpenFiles_UsesMultipleAndNewlineSeparator()
    {
        var req = new NativeFileDialogRequest(
            Title: "Add Projects",
            Mode: NativeFileDialogMode.OpenFiles,
            Filters: ["*.mrender ; Projects"]);

        var args = NativeFileDialogCommandBuilder.BuildZenityArguments(req);

        Assert.Contains("--multiple", args);
        Assert.Contains("--separator=\n", args);
    }

    [Fact]
    public void BuildKDialogArguments_HandlesAllModes()
    {
        var openArgs = NativeFileDialogCommandBuilder.BuildKDialogArguments(new NativeFileDialogRequest(
            "Open", NativeFileDialogMode.OpenFile, ["*.bvh ; BVH Motion"], "/tmp"));
        Assert.Equal(["--title", "Open", "--getopenfilename", "/tmp", "BVH Motion (*.bvh);;All Files (*)"], openArgs);

        var dirArgs = NativeFileDialogCommandBuilder.BuildKDialogArguments(new NativeFileDialogRequest(
            "Folder", NativeFileDialogMode.OpenDir, [], "/tmp"));
        Assert.Equal(["--title", "Folder", "--getexistingdirectory", "/tmp"], dirArgs);

        var saveArgs = NativeFileDialogCommandBuilder.BuildKDialogArguments(new NativeFileDialogRequest(
            "Save", NativeFileDialogMode.SaveFile, ["*.mp4 ; MP4"], "/tmp", "out.mp4"));
        Assert.Equal(["--title", "Save", "--getsavefilename", "/tmp/out.mp4", "MP4 (*.mp4);;All Files (*)"], saveArgs);

        var multiArgs = NativeFileDialogCommandBuilder.BuildKDialogArguments(new NativeFileDialogRequest(
            "Multi", NativeFileDialogMode.OpenFiles, ["*.mrender ; Projects"], "/tmp"));
        Assert.Equal(["--title", "Multi", "--multiple", "--separate-output", "--getopenfilename", "/tmp", "Projects (*.mrender);;All Files (*)"], multiArgs);
    }

    [Fact]
    public void ParseExternalProcessResult_DistinguishesSelectedCanceledAndFailed()
    {
        var selectedMulti = NativeFileDialogCommandBuilder.ParseExternalProcessResult(
            LinuxNativeDialogBackend.Zenity, 0, "/a/one.mrender\n/a/two.mrender\n", "", NativeFileDialogMode.OpenFiles);
        Assert.Equal(ExternalFileDialogOutcomeKind.Selected, selectedMulti.Kind);
        Assert.Equal(["/a/one.mrender", "/a/two.mrender"], selectedMulti.Paths);

        var canceled = NativeFileDialogCommandBuilder.ParseExternalProcessResult(
            LinuxNativeDialogBackend.Zenity, 1, "", "Gtk-Message: theme warning", NativeFileDialogMode.OpenFile);
        Assert.Equal(ExternalFileDialogOutcomeKind.Canceled, canceled.Kind);
        Assert.Empty(canceled.Paths);

        var displayFailed = NativeFileDialogCommandBuilder.ParseExternalProcessResult(
            LinuxNativeDialogBackend.Zenity, 1, "", "Gtk-WARNING **: cannot open display: :0", NativeFileDialogMode.OpenFile);
        Assert.Equal(ExternalFileDialogOutcomeKind.Failed, displayFailed.Kind);

        var crashed = NativeFileDialogCommandBuilder.ParseExternalProcessResult(
            LinuxNativeDialogBackend.KDialog, 127, "", "kdialog: not found", NativeFileDialogMode.OpenFile);
        Assert.Equal(ExternalFileDialogOutcomeKind.Failed, crashed.Kind);
    }
}
