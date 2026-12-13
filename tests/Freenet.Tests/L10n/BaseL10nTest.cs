using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.L10n;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.L10n.Tests;

public class BaseL10nTest {
    
    [Fact]
    public void TestAddL10nSubstitution() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode boldNode = new HTMLNode("b");
        l10n.AddL10nSubstitution(node, "test.substitution",
                new string[] {"bold"},
                new HTMLNode[] {boldNode});
        assertEquals("Text with <b>loud</b> string", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionExtra() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode boldNode = new HTMLNode("b");
        HTMLNode extraNode = new HTMLNode("extra");
        l10n.AddL10nSubstitution(node, "test.substitution",
                new string[] {"bold", "extra"},
                new HTMLNode[] {boldNode, extraNode});
        assertEquals("Text with <b>loud</b> string", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionUnclosed() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode imgNode = new HTMLNode("img");
        l10n.AddL10nSubstitution(node, "test.unclosedSubstitution",
                new string[] {"image"},
                new HTMLNode[] {imgNode});
        assertEquals("Text with <img /> unclosed substitution", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionUnclosedMissing() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        l10n.AddL10nSubstitution(node, "test.unclosedSubstitution",
                new string[] {},
                new HTMLNode[] {});
        assertEquals("Text with  unclosed substitution", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionMultiple() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode rep1Node = new HTMLNode("r1");
        HTMLNode rep2Node = new HTMLNode("r2");
        HTMLNode rep3Node = new HTMLNode("r3");
        l10n.AddL10nSubstitution(node, "test.multipleSubstitution",
                new string[] {"rep2", "rep1", "rep3"},
                new HTMLNode[] {rep2Node, rep1Node, rep3Node});
        assertEquals("<r1>Rep 1</r1><r2>Rep 2</r2> and <r3>Rep 3</r3>", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionMissing() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode rep2Node = new HTMLNode("r2");
        HTMLNode rep3Node = new HTMLNode("r3");
        l10n.AddL10nSubstitution(node, "test.multipleSubstitution",
                new string[] {"rep2", "rep3"},
                new HTMLNode[] {rep2Node, rep3Node});
        assertEquals("Rep 1<r2>Rep 2</r2> and <r3>Rep 3</r3>", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionNested() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode innerNode = new HTMLNode("in");
        HTMLNode outerNode = new HTMLNode("out");
        l10n.AddL10nSubstitution(node, "test.nestedSubstitution",
                new string[] {"inner", "outer"},
                new HTMLNode[] {innerNode, outerNode});
        assertEquals("<out>Text and <in>replacement</in></out>", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionDouble() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode tagNode = new HTMLNode("tag");
        l10n.AddL10nSubstitution(node, "test.doubleSubstitution",
                new string[] {"tag"},
                new HTMLNode[] {tagNode});
        assertEquals("<tag></tag>content<tag></tag>", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionSelfNested() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode tagNode = new HTMLNode("tag");
        l10n.AddL10nSubstitution(node, "test.selfNestedSubstitution",
                new string[] {"tag"},
                new HTMLNode[] {tagNode});
        // it would be nice to handle this correctly, but it seems like more trouble than it's worth
        //assertEquals("<tag>content <tag>nested</tag></tag>", node.GenerateChildren());
        assertEquals("test.selfNestedSubstitution", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionSelfNestedEmpty() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode tagNode = new HTMLNode("tag");
        l10n.AddL10nSubstitution(node, "test.emptySelfNestedSubstitution",
                new string[] {"tag"},
                new HTMLNode[] {tagNode});
        assertEquals("<tag>content <tag></tag>nested</tag>", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionMissingBrace() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode okNode = new HTMLNode("ok");
        l10n.AddL10nSubstitution(node, "test.missingBraceSubstitution",
                new string[] {"ok"},
                new HTMLNode[] {okNode});
        assertEquals("test.missingBraceSubstitution", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionUnmatchedClose() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        HTMLNode node = new HTMLNode("div");
        HTMLNode okNode = new HTMLNode("ok");
        l10n.AddL10nSubstitution(node, "test.unmatchedCloseSubstitution",
                new string[] {"ok"},
                new HTMLNode[] {okNode});
        assertEquals("test.unmatchedCloseSubstitution", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionFallback() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        HTMLNode node = new HTMLNode("div");
        HTMLNode tagNode = new HTMLNode("tag");
        l10n.AddL10nSubstitution(node, "test.badSubstitutionFallback",
                new string[] {"tag"},
                new HTMLNode[] {tagNode});
        assertEquals("Fallback <tag></tag>", node.GenerateChildren());
    }
    
    [Fact]
    public void TestAddL10nSubstitutionMissingFallback() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        HTMLNode node = new HTMLNode("div");
        HTMLNode boldNode = new HTMLNode("b");
        l10n.AddL10nSubstitution(node, "test.substitution",
                new string[] {"bold"},
                new HTMLNode[] {boldNode});
        assertEquals("Text with <b>loud</b> string", node.GenerateChildren());
    }
    
    [Fact]
    public void TestGetString() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        string value = l10n.GetString("test.sanity");
        assertEquals("Sane", value);
    }

    [Fact]
    public void TestGetStringOverridden() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH);
        string value = l10n.GetString("test.override");
        assertEquals("Overridden", value);
    }

    [Fact]
    public void TestGetStringFallback() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        string value = l10n.GetString("test.sanity");
        assertEquals("Sane", value);
    }

    [Fact]
    public void TestGetStringFallbackOverridden() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        string value = l10n.GetString("test.override");
        assertEquals("Not overridden", value);
    }

    [Fact]
    public void TestGetStringNonexistent() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        string value = l10n.GetString("test.nonexistent");
        assertEquals("test.nonexistent", value);
    }

    [Fact]
    public void TestGetDefaultString() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        string value = l10n.GetDefaultString("test.badSubstitutionFallback");
        assertEquals("Fallback ${tag}", value);
    }

    [Fact]
    public void TestGetDefaultStringFallback() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        string value = l10n.GetDefaultString("test.sanity");
        assertEquals("Sane", value);
    }

    [Fact]
    public void TestGetDefaultStringNonexistent() {
        BaseL10n l10n = CreateTestL10n(BaseL10n.LANGUAGE.GERMAN);
        string value = l10n.GetDefaultString("test.nonexistent");
        assertEquals("test.nonexistent", value);
    }
    
    [Fact]
    public void TestStrings() {
        foreach (BaseL10n.LANGUAGE lang in BaseL10n.LANGUAGE.Values()) {
            BaseL10n l10n = CreateL10n(lang);
            SimpleFieldSet fields = l10n.GetCurrentLanguageTranslation();
            if (fields != null) {
                for (IJavaIterator<string> itr = fields.KeyIterator(); itr.HasNext();) {
                    string key = itr.Next();
                    string value = fields.Get(key);
                    try {
                        l10n.AttemptParse(value);
                    } catch (L10nParseException e) {
                        fail("Error in "+key+" for "+lang+": "+e.Message);
                    }
                }
            }
        }
    }

    [Fact]
    public void OverrideFileCanBeReadFromClasspath() {
        BaseL10n l10n = new BaseL10n("freenet/l10n", "freenet.l10n.${lang}.properties", "freenet/l10n/BaseL10nTest.properties",
                BaseL10n.LANGUAGE.GetDefault(), typeof(BaseL10nTest).Assembly);
        assertEquals("overridden in classpath", l10n.GetString("override-from-classpath"));
    }

    public static BaseL10n CreateL10n(BaseL10n.LANGUAGE lang) {
        // Java read src/freenet/l10n/ from disk; the main translations are embedded resources here.
        return new BaseL10n("freenet/l10n/", "freenet.l10n.${lang}.properties",
                "freenet/l10n/freenet.l10n.${lang}.override.properties", lang);
    }

    public static BaseL10n CreateTestL10n(BaseL10n.LANGUAGE lang) {
        // The test translations and override file are embedded resources of the test assembly.
        return new BaseL10n("freenet/l10n/", "freenet.l10n.${lang}.test.properties",
                "freenet/l10n/freenet.l10n.${lang}.override.properties", lang, typeof(BaseL10nTest).Assembly);
    }

    /**
     * Creates a new {@link BaseL10n} for the given language, using the
     * given override file. The override file can be used to use a different
     * translation for every test, by supplying resource names from the
     * classpath for files named differently for each test.
     *
     * @param lang The language to use
     * @param overrideFile The override file
     * @return A {@link BaseL10n} object
     */
    private static BaseL10n CreateTestL10n(BaseL10n.LANGUAGE lang, string overrideFile) {
        return new BaseL10n("freenet/l10n/", "freenet.l10n.${lang}.test.properties", overrideFile, lang, typeof(BaseL10nTest).Assembly);
    }

    /**
     * Installs a {@link #CreateTestL10n(BaseL10n.LANGUAGE) BaseL10n} with
     * translations read from the test classpath into the global
     * {@link NodeL10n}, allowing tests for translation keys.
     */
    public static void UseTestTranslation() {
        NodeL10n.SetBase(CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH));
    }

    /**
     * Installs a {@link #CreateTestL10n(BaseL10n.LANGUAGE) BaseL10n} with
     * translations read from the test classpath into the global
     * {@link NodeL10n}, allowing tests for translation keys. By using
     * a different file for each test, test-specific translations can be used
     * to verify translations with substitutions (such as the ones we use
     * for HTML). By not including the magic string {@code "${lang}"}
     * in the override file, the language used will be ignored for building
     * the actual override filename.
     *
     * @param overrideFile The name of a resource from the classpath,
     * 		or a file in the local filesystem, containing translation
     * 		properties
     */
    public static void UseTestTranslation(string overrideFile) {
        NodeL10n.SetBase(CreateTestL10n(BaseL10n.LANGUAGE.ENGLISH, overrideFile));
    }

}
