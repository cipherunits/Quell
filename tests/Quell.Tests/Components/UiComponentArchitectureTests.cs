using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Quell.Tests.Components;

/// <summary>
/// Structural and architectural guardrail tests that keep Quell's UI componentization
/// uniform, modular, theme-symmetric, and free of dead/orphan components.
/// </summary>
public sealed class UiComponentArchitectureTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Quell.csproj")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Quell.csproj root directory.");
    }

    private static IReadOnlyList<string> GetSourceFiles(string repoRoot, params string[] extensions)
    {
        var extSet = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(repoRoot, "*.*", SearchOption.AllDirectories)
            .Where(path =>
            {
                if (!extSet.Contains(Path.GetExtension(path))) return false;
                var rel = Path.GetRelativePath(repoRoot, path);
                return !rel.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith("tests" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            })
            .ToList();
    }

    [Fact]
    public void AllComponents_AreReferencedInCodebase_NoOrphanComponents()
    {
        var root = FindRepoRoot();
        var componentsDir = Path.Combine(root, "Components");
        var componentAxamls = Directory.EnumerateFiles(componentsDir, "*.axaml", SearchOption.AllDirectories).ToList();
        var allSources = GetSourceFiles(root, ".axaml", ".cs")
            .ToDictionary(p => p, File.ReadAllText);

        var orphans = new List<string>();

        foreach (var compPath in componentAxamls)
        {
            var compName = Path.GetFileNameWithoutExtension(compPath);
            var codeBehindName = compName + ".axaml.cs";
            var pattern = new Regex($@"\b{Regex.Escape(compName)}\b", RegexOptions.CultureInvariant);

            bool referencedElsewhere = allSources.Any(kvp =>
            {
                var fileName = Path.GetFileName(kvp.Key);
                if (fileName.Equals(compName + ".axaml", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals(codeBehindName, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return pattern.IsMatch(kvp.Value);
            });

            if (!referencedElsewhere)
            {
                orphans.Add(Path.GetRelativePath(root, compPath));
            }
        }

        Assert.True(orphans.Count == 0,
            "Found unused/orphan UI components with zero references:\n - " + string.Join("\n - ", orphans));
    }

    [Fact]
    public void AllFeatureComponents_DeclareCompiledDataType()
    {
        var root = FindRepoRoot();
        var styledPropertyPrimitives = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ModalOverlayComponent.axaml",
            "ToolWindowHeaderComponent.axaml"
        };

        var axamlFiles = Directory.EnumerateFiles(Path.Combine(root, "Components"), "*.axaml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "Views"), "*.axaml", SearchOption.AllDirectories))
            .ToList();

        var missing = new List<string>();
        foreach (var file in axamlFiles)
        {
            if (styledPropertyPrimitives.Contains(Path.GetFileName(file)))
            {
                continue;
            }

            var content = File.ReadAllText(file);
            if (!content.Contains("x:DataType=", StringComparison.Ordinal))
            {
                missing.Add(Path.GetRelativePath(root, file));
            }
        }

        Assert.True(missing.Count == 0,
            "UI components/views missing compiled x:DataType:\n - " + string.Join("\n - ", missing));
    }

    [Fact]
    public void AllFeatureModals_UseUnifiedModalOverlayComponent_AndNeverDuplicateBackdropChrome()
    {
        var root = FindRepoRoot();
        var modalsDir = Path.Combine(root, "Components", "Modals");
        var featureModals = Directory.EnumerateFiles(modalsDir, "*ModalComponent.axaml", SearchOption.TopDirectoryOnly)
            .ToList();

        Assert.Equal(11, featureModals.Count);

        var violations = new List<string>();
        foreach (var modalPath in featureModals)
        {
            var name = Path.GetFileName(modalPath);
            var text = File.ReadAllText(modalPath);

            if (!text.Contains("<components:ModalOverlayComponent", StringComparison.Ordinal))
            {
                violations.Add($"{name}: must wrap content in <components:ModalOverlayComponent>");
            }

            if (text.Contains("Classes=\"modal-backdrop\"", StringComparison.Ordinal) ||
                text.Contains("Classes=\"modal-dialog-card\"", StringComparison.Ordinal))
            {
                violations.Add($"{name}: must not duplicate modal-backdrop or modal-dialog-card chrome");
            }

            if (Regex.IsMatch(text, @"<components:ModalOverlayComponent[^>]*\bWidth=""\d+", RegexOptions.Singleline))
            {
                violations.Add($"{name}: must use responsive DialogMaxWidth instead of fixed Width");
            }
        }

        Assert.True(violations.Count == 0,
            "Modal unification violations:\n - " + string.Join("\n - ", violations));

        // Anti-flicker guard: ModalOverlayComponent owns the single GPU entrance animation;
        // ClassicStyles.axaml must not define a competing Border.modal-dialog-card animation,
        // and ModalOverlayComponent must not stack GpuModalEntranceBehavior on top of CSS animations.
        var overlayText = File.ReadAllText(Path.Combine(modalsDir, "ModalOverlayComponent.axaml"));
        var classicStylesText = File.ReadAllText(Path.Combine(root, "Resources", "ClassicStyles.axaml"));
        Assert.DoesNotContain("GpuModalEntranceBehavior", overlayText, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Border\.modal-dialog-card""\s*>\s*(?:(?!</Style>).)*<Style\.Animations>", classicStylesText);
    }

    [Fact]
    public void ModalHostOverlayComponent_IsSingleSourceOfTruth_ForMainWindowAndMainView()
    {
        var root = FindRepoRoot();
        var modalHostText = File.ReadAllText(Path.Combine(root, "Components", "Modals", "ModalHostOverlayComponent.axaml"));
        var mainWindowText = File.ReadAllText(Path.Combine(root, "Views", "MainWindow.axaml"));
        var mainViewText = File.ReadAllText(Path.Combine(root, "Views", "MainView.axaml"));

        Assert.Contains("<components:ModalHostOverlayComponent", mainWindowText, StringComparison.Ordinal);
        Assert.Contains("<components:ModalHostOverlayComponent", mainViewText, StringComparison.Ordinal);

        // Neither MainWindow nor MainView should directly duplicate individual modal tags.
        Assert.DoesNotMatch(@"<components:\w+ModalComponent\b", mainWindowText);
        Assert.DoesNotMatch(@"<components:\w+ModalComponent\b", mainViewText);

        // ModalHostOverlayComponent must register every *ModalComponent.axaml exactly once.
        var featureModalNames = Directory.EnumerateFiles(
                Path.Combine(root, "Components", "Modals"),
                "*ModalComponent.axaml",
                SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .OrderBy(n => n)
            .ToList();

        foreach (var modalName in featureModalNames)
        {
            Assert.Contains($"<components:{modalName}", modalHostText, StringComparison.Ordinal);
        }

        // Verify ZIndex values inside ModalHostOverlayComponent are unique.
        var zMatches = Regex.Matches(modalHostText, @"ZIndex=""(\d+)""")
            .Select(m => int.Parse(m.Groups[1].Value))
            .ToList();
        Assert.Equal(featureModalNames.Count, zMatches.Count);
        Assert.Equal(zMatches.Count, zMatches.Distinct().Count());
    }

    [Fact]
    public void AllAxamlFiles_ContainZeroUnicodeEmojis()
    {
        var root = FindRepoRoot();
        var axamlFiles = GetSourceFiles(root, ".axaml");
        // Matches surrogate-pair emoji ranges (U+1F000..U+1FAFF) and common dingbat/misc symbols (U+2600..U+27BF).
        var emojiRegex = new Regex(@"[\uD83C-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u26FF\u2700-\u27BF]", RegexOptions.Compiled);

        var hits = new List<string>();
        foreach (var file in axamlFiles)
        {
            var text = File.ReadAllText(file);
            if (emojiRegex.IsMatch(text))
            {
                hits.Add(Path.GetRelativePath(root, file));
            }
        }

        Assert.True(hits.Count == 0,
            "Found Unicode emoji characters in AXAML (use Fluent/Material vector icons instead):\n - " + string.Join("\n - ", hits));
    }

    [Fact]
    public void LightAndDarkThemes_DefineSymmetricalAppBrushTokens()
    {
        var root = FindRepoRoot();
        var lightKeys = ExtractResourceKeys(Path.Combine(root, "Themes", "LightTheme.axaml"));
        var darkKeys = ExtractResourceKeys(Path.Combine(root, "Themes", "DarkTheme.axaml"));

        var onlyInLight = lightKeys.Except(darkKeys).OrderBy(k => k).ToList();
        var onlyInDark = darkKeys.Except(lightKeys).OrderBy(k => k).ToList();

        Assert.True(onlyInLight.Count == 0 && onlyInDark.Count == 0,
            $"Theme token mismatch.\nOnly in LightTheme: {string.Join(", ", onlyInLight)}\nOnly in DarkTheme: {string.Join(", ", onlyInDark)}");
    }

    [Fact]
    public void DecomposedCoreComponents_StayWithinModularSizeCeilings()
    {
        var root = FindRepoRoot();

        AssertMaxLines(Path.Combine(root, "Components", "Panels", "SidebarComponent.axaml"), 160);
        AssertMaxLines(Path.Combine(root, "Components", "Panels", "SidebarComponent.axaml.cs"), 40);
        AssertMaxLines(Path.Combine(root, "Components", "Modals", "UserManagementModalComponent.axaml"), 520);
        AssertMaxLines(Path.Combine(root, "Components", "Navigation", "NavbarComponent.axaml"), 720);
        AssertMaxLines(Path.Combine(root, "Views", "MainWindow.axaml"), 100);
        AssertMaxLines(Path.Combine(root, "Views", "MainView.axaml"), 100);
    }

    [Fact]
    public void SplashArtworkAndCrossPlatformDockIcons_AreUpToDateAndMultiResolution()
    {
        var root = FindRepoRoot();

        // Splash artwork replaced and stale duplicate removed
        var splashPath = Path.Combine(root, "Assets", "Images", "quell_splash.jpg");
        var staleSplashPath = Path.Combine(root, "Assets", "Images", "splash_screen.jpg");
        Assert.True(File.Exists(splashPath), "Expected Assets/Images/quell_splash.jpg to exist.");
        Assert.False(File.Exists(staleSplashPath), "Stale duplicate Assets/Images/splash_screen.jpg should be removed.");
        Assert.True(new FileInfo(splashPath).Length > 100_000, "New splash artwork should be high-resolution.");

        // Windows/Cross-platform ICO contains full HiDPI taskbar sizes (including 20, 24, 40, 96, 256)
        var icoPath = Path.Combine(root, "Assets", "quell_icon.ico");
        var icoBytes = File.ReadAllBytes(icoPath);
        int entryCount = BitConverter.ToUInt16(icoBytes, 4);
        var sizes = new HashSet<int>();
        for (int i = 0; i < entryCount; i++)
        {
            int w = icoBytes[6 + (i * 16)];
            sizes.Add(w == 0 ? 256 : w);
        }

        foreach (int expected in new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 })
        {
            Assert.Contains(expected, sizes);
        }

        // Linux hicolor & macOS iconset PNGs exist across all required resolutions
        foreach (int sz in new[] { 16, 32, 48, 64, 128, 256, 512 })
        {
            Assert.True(File.Exists(Path.Combine(root, "packaging", "icons", "hicolor", $"{sz}x{sz}", "apps", "quell.png")));
        }

        Assert.True(File.Exists(Path.Combine(root, "packaging", "icons", "macos", "quell.iconset", "icon_512x512@2x.png")));
    }

    private static HashSet<string> ExtractResourceKeys(string axamlPath)
    {
        var doc = XDocument.Load(axamlPath);
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        return doc.Descendants()
            .Select(el => el.Attribute(xNs + "Key")?.Value)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static void AssertMaxLines(string path, int maxLines)
    {
        var lineCount = File.ReadAllLines(path).Length;
        Assert.True(lineCount <= maxLines,
            $"{Path.GetFileName(path)} has {lineCount} lines, exceeding modular ceiling of {maxLines}.");
    }
}
