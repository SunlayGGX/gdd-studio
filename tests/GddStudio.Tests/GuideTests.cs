using GddStudio.Helpers;
using GddStudio.Knowledge;
using GddStudio.Views;
using static GddStudio.Tests.CoreTests;

namespace GddStudio.Tests;

public class GuideTests
{
    [Fact]
    public void Every_template_section_and_fact_teaches_with_an_example_and_a_tip()
    {
        Assert.All(Catalog.Templates, t => Assert.False(string.IsNullOrWhiteSpace(t.Advice), t.Key));
        Assert.All(Catalog.Templates.SelectMany(t => t.Sections), s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Example), s.Heading);
            Assert.False(string.IsNullOrWhiteSpace(s.Tip), s.Heading);
        });
        Assert.All(Catalog.Facts, f => Assert.False(string.IsNullOrWhiteSpace(f.Example), f.Key));
        // An example of a tag or choice field is made of the field's own suggestions, as the user would fill it.
        Assert.All(Catalog.Facts.Where(f => f.Kind is FactKind.Tags), f => Assert.All(Tags.Split(f.Example), tag => Assert.Contains(tag, f.Suggestions)));
        Assert.All(Catalog.Facts.Where(f => f.Kind is FactKind.Choice), f => Assert.Contains(f.Example, f.Suggestions));
    }

    [Fact]
    public void Document_headings_find_their_template_section()
    {
        var gdd = Catalog.Template("gdd");
        Assert.Equal("Core gameplay", Catalog.SectionFor(gdd, "2. Core gameplay")?.Heading);
        Assert.Equal("Controls", Catalog.SectionFor(gdd, " controls ")?.Heading);
        Assert.Null(Catalog.SectionFor(gdd, "Notes from Tuesday"));
        Assert.Null(Catalog.SectionFor(Catalog.Template("blank"), "1. Overview"));
    }

    [Fact]
    public void Guide_covers_every_stage_template_and_fact_and_renders() => Sta(() =>
    {
        var terms = Guide.Chapters.SelectMany(c => c.Blocks).Where(b => b.Kind == GuideKind.Term).Select(b => b.Text[0]).ToHashSet();
        Assert.All(Catalog.Templates.Where(t => t.StageKey.Length > 0), t => Assert.Contains(t.Name, terms));
        Assert.All(Catalog.Facts, f => Assert.Contains(f.Label, terms));
        Assert.Equal(Guide.Chapters.Length, Guide.Chapters.Select(c => c.Key).Distinct().Count());
        Assert.All(Guide.Chapters, c => Assert.True(GuideView.Render(c).Blocks.Count > 3, c.Key));
    });
}
