namespace GddStudio.Knowledge;

public enum GuideKind { Heading, Text, Bullets, Steps, Term, Example }

/// <summary>One block of a guide chapter. A Term is a bold lead followed by its text; the others use only Text.</summary>
public sealed record GuideBlock(GuideKind Kind, string[] Text);

public sealed record GuideChapter(string Key, string Title, string Summary, GuideBlock[] Blocks);

/// <summary>The beginner's guide: what design documents are, how to write them well, and the words of the trade.</summary>
public static class Guide
{
    public static readonly GuideChapter[] Chapters =
    [
        new("start", "Start here", "What design documents are, and how GDD Studio helps you write them.",
        [
            P("A game design document describes the game a team is making: what the player does, why it is fun, and what has to be built. It turns the ideas in someone's head into something the whole team can read, discuss and build from."),
            P("Studios rarely write one giant book any more. They write a set of shorter documents, each with its reader and its moment in production: a one-pager to share the idea, a pitch to find money, a game design document (GDD) as the overview, a specification for each feature, an art bible for the artists, a document per level, and so on. GDD Studio gives you that whole set as templates, organised by stage of production."),
            H("Who reads them"),
            B("Designers, to agree on what the game is.",
              "Programmers, artists and audio designers, to build it.",
              "QA testers, to check it works as intended.",
              "Producers, publishers and investors, to plan and fund it.",
              "You, six months from now, to remember why a decision was made."),
            H("How GDD Studio guides you"),
            N("Create a project and fill in its fact sheet: genre, core loop, audience, platforms… You write each fact once, and every template that asks for it starts with your answer.",
              "Open the Pipeline page. It shows the stages of production, what each one must achieve, and the documents it needs, with their progress.",
              "Create a document from a template. A guided form asks one question per section, with an example and a tip, and fills in what the fact sheet already knows.",
              "Write in the editor. Sections you haven't answered keep a grey prompt. The Writing help panel shows an example and a tip for the section you are in, and Next (F11) takes you to the next section to write.",
              "Add pictures: screenshots, sketches, maps and moodboards make documents much clearer.",
              "Ask for a review, then approve. The status tells the team which documents they can rely on.",
              "Share: invite teammates from the Team page, export to Word or a web page, or print to PDF."),
            H("If you are new to this"),
            P("Start with the High Concept One-Pager. It takes an hour, and it makes you decide what the game is. Then write the Pitch Document if you need funding, build a prototype, and start the Game Design Document once the prototype shows the core loop is fun."),
            P($"Every example in GDD Studio describes the same imaginary game, {Catalog.ExampleGame}: a co-op roguelite in a haunted forest. Follow it from document to document to see how one game is described, from the first idea to the post-mortem."),
        ]),

        new("writing", "Writing good documents", "The habits that make documents people actually read and use.",
        [
            P("A design document is a tool for the people who make the game. These habits make the difference between a document the team uses every day and one nobody opens."),
            T("Know your reader", "Programmers need rules and numbers, artists need references, producers need scope and dates. Before you write, ask who will use the document and what they need from it."),
            T("Start with why", "Say what each feature is for and which design pillar it serves. People who know why make good decisions without having to ask you."),
            T("Be specific", "“Enemies are fast” can't be built or tested. “Shades move at 6 m/s, 20% faster than the player” can."),
            T("Keep it short", "Nobody reads a 300-page document. Use headings, short paragraphs, bullet points and tables. Put details in separate documents and point to them."),
            T("Show, don't only tell", "A sketch, a screenshot, a diagram or a moodboard explains in seconds what takes a page of text. Add pictures wherever they help."),
            T("Give examples", "Describe one concrete moment of play. It clears up more than a page of abstract rules."),
            T("Make it testable", "Write acceptance criteria a tester can mark pass or fail, and targets that can be measured."),
            T("One source of truth", "Each fact lives in one place and other documents point to it: two copies of the same rule always end up disagreeing. The project fact sheet does this for the basics."),
            T("Keep it alive", "A design document is never finished. Update it when the game changes, date your decisions, and mark what is still open. An outdated document is worse than none."),
            T("Name owners and dates", "Open questions, risks and action items need a person and a deadline, or nothing happens."),
            T("Get it read", "Ask for a review, walk the team through it, and listen. A document nobody read changes nothing."),
            H("Common mistakes"),
            B("Writing everything before prototyping: the game will change, and so will the document.",
              "Describing the dream instead of the plan: say what will really be built, with this team and this budget.",
              "Vague words without explanation: fun, intuitive, epic, immersive.",
              "No priorities: if everything is important, nothing is.",
              "Copying the same content into several documents instead of pointing to it.",
              "Hiding problems: a risk or an open question that is written down is half solved."),
        ]),

        new("pipeline", "Stages of production", "The stages of game production, what each one must achieve, and the documents it needs.",
        [
            P("Most games go through the same stages, whatever their size. Each stage ends with a gate: a decision to continue, change course or stop. The documents of a stage help the team pass its gate. Small teams merge some stages, but the order stays the same."),
            .. Catalog.Stages.SelectMany(stage => (GuideBlock[])
            [
                H(stage.Name),
                P(stage.Summary),
                B(stage.Goals),
                T("Gate", stage.Gate),
                .. Catalog.TemplatesFor(stage.Key).Select(t => T(t.Name, $"{t.Purpose} Usually written by: {t.Owner}.")),
            ]),
        ]),

        new("facts", "The fact sheet", "Every field of the project fact sheet: what it means and what to write.",
        [
            P("The fact sheet holds the basic facts of your game. You write each one once, and every template that asks for it starts with your answer, so the pitch, the GDD and the others stay consistent. Open it with Fact sheet, next to the project name. Only the title is required: fill in the rest as soon as you know it, and change it whenever the game changes."),
            P("Answers you give in a template's form can also fill empty fields of the fact sheet: keep “Save new answers to the project fact sheet” ticked when you create the document."),
            .. Catalog.Facts.GroupBy(f => f.Group).SelectMany(group => (GuideBlock[])
            [
                H(group.Key),
                .. group.SelectMany(f => (GuideBlock[]) [T(f.Label, f.Hint), X(f.Example)]),
            ]),
        ]),

        new("pictures", "Pictures, videos and files", "Add screenshots, sketches, maps, moodboards, videos and any other file to your documents.",
        [
            P("Pictures are often the clearest part of a design document. A level map, a screen mock-up, a flow diagram or a moodboard explains in seconds what would take a page of text. A gameplay capture or a sound mock-up says even more."),
            H("Adding them"),
            B("Picture, in the editor's toolbar: choose one or more picture files.",
              "Moodboard, in the toolbar: choose several pictures; they are laid out in a grid with a caption under each.",
              "Attach, in the toolbar: videos, sounds, 3D models, PDFs, spreadsheets… any file. The page shows a card for it.",
              "Paste (Ctrl+V) a screenshot, or a picture copied from a web browser or an image editor.",
              "Drag files from File Explorer onto the page. Several pictures dropped together make a moodboard."),
            H("Working with them"),
            B("Right-click a picture to make it small, medium, large or as wide as the page, to view it full size, to open it in another app, to save a copy, or to show it in its folder.",
              "Double-click a picture to view it full size; double-click a card to open its file in the app Windows uses for it.",
              "Type a caption under a picture to say what it shows and what to take from it.",
              "In the browser view, pictures open at full size, and videos and sounds play in the page."),
            H("Where they are kept"),
            P("Every file you add is copied, as it is and at full quality, into the library folder: Pictures, Videos, Audio, Models or Files, then a folder per project. The documents only point to them. To find a file, right-click it and choose Show in folder."),
            P("Removing a picture from a document leaves its file in the folder: another document may use it, and nothing is lost by mistake. To replace a picture everywhere it appears, replace its file in the folder with one of the same name."),
            H("What to show in each document"),
            T("One-pager and pitch", "key art, a mock screenshot, a moodboard of the mood."),
            T("Art bible", "moodboards, colour swatches, silhouettes, and right and wrong examples side by side."),
            T("Level design document", "the map, with the critical path and the landmarks marked."),
            T("Feature specification", "flow diagrams and mock-ups of the feedback."),
            T("UI/UX specification", "wireframes, the screen flow diagram, the final mock-ups."),
            T("Character design sheet", "concept art, turnaround, expressions."),
            T("Technical design document", "architecture diagrams."),
            P("Reference pictures from other games, films or artists are fine in internal documents. Don't publish them: they belong to their authors."),
        ]),

        new("review", "Review and approval", "What the statuses mean, and how to review a document.",
        [
            H("Statuses"),
            T("Draft", "being written: expect it to change."),
            T("In review", "ready for teammates to read and comment. Tell them, and give a date for comments."),
            T("Approved", "the team's reference: people can build from it. If it must change, put it back in review."),
            T("Obsolete", "kept for history, but no longer true. Say in its first line what replaced it."),
            H("Review checklist"),
            B("Does every section answer its question, with no grey guidance left?",
              "Could someone build or test from it without asking the author?",
              "Does it agree with the fact sheet and the other documents?",
              "Are numbers, priorities and owners given where they are needed?",
              "Would a picture make something clearer?",
              "Do open questions have an owner and a date?",
              "Have the people who will build it read it?"),
            P("GDD Studio asks for confirmation before you approve a document that still shows template guidance."),
        ]),

        new("glossary", "Glossary", "The game development words used in the templates.",
        [
            T("Acceptance criteria", "statements a tester can mark pass or fail to decide whether a feature works as specified."),
            T("Alpha", "the milestone where every feature is in the game and it can be played from start to end, even with placeholder content."),
            T("Beta", "the milestone where all content is in; what remains is bug fixing, polish and optimisation."),
            T("Blocker", "a bug serious enough to stop a release or stop testing, such as a crash or a lost save."),
            T("Build", "a playable version of the game made from the current code and assets."),
            T("Certification", "the checks a console maker or store runs before a game can be released (PlayStation TRC, Xbox requirements, Nintendo Lotcheck)."),
            T("Comparable titles", "existing games used to explain yours and to estimate its market. Also called comps."),
            T("Core loop", "the actions players repeat throughout the game, and the reward that makes them want to repeat them."),
            T("Critical path", "the route through a level, or the game, that a player must take to finish it."),
            T("Definition of done", "the team's shared list of conditions for calling a task, a feature or a milestone finished."),
            T("Design pillars", "three to five principles every design decision must respect."),
            T("DLC", "downloadable content: paid or free additions released after the game."),
            T("Early Access", "selling an unfinished game while it is still in development, with player feedback shaping it."),
            T("EFIGS", "English, French, Italian, German and Spanish: the usual first set of languages for Western releases."),
            T("Feature creep", "the steady growth of features beyond the plan, which delays projects. Also called scope creep."),
            T("Gold", "the final version approved for release, after certification. Also called the release candidate."),
            T("Greenlight", "the decision to fund and start a project, or its next stage."),
            T("Grey-box", "a level or prototype built from simple shapes without final art, to test gameplay quickly. Also called white-box or block-out."),
            T("High concept", "the game summed up in one or two sentences."),
            T("HUD", "heads-up display: the information shown on screen during play, such as health or a minimap."),
            T("KPI", "key performance indicator: a number that shows whether a goal is met, such as the share of players who come back after 7 days."),
            T("LiveOps", "running a game after its launch with updates, events and community management."),
            T("LQA", "linguistic quality assurance: checking translations inside the running game."),
            T("Meta progression", "progress kept between sessions or runs, such as unlocks."),
            T("Milestone", "a dated point in production with defined deliverables."),
            T("Moodboard", "a collage of pictures showing the intended look and feel."),
            T("Pipeline", "the tools and steps that take an asset from the tool it was made in to the game. Also the sequence of production stages."),
            T("Player fantasy", "what the game lets the player be or feel."),
            T("Playtest", "a session where people play the game while the team watches and collects feedback."),
            T("Post-mortem", "a review after a project to record what went right, what went wrong and what to change."),
            T("Prototype", "a quick, rough version of a game or feature built to answer one question."),
            T("Retention", "the share of players who come back after a given time, such as 1, 7 or 30 days."),
            T("Roguelike, roguelite", "games built from short runs through generated levels, where death restarts the run. Roguelites keep some progress between runs."),
            T("Scope", "everything a project plans to deliver."),
            T("Sources and sinks", "where a game currency comes from (sources) and where it is spent or removed (sinks)."),
            T("Telemetry", "gameplay data the game sends to show how people play."),
            T("Tuning", "adjusting numbers such as damage, speed or costs until the game feels and balances right."),
            T("USP", "unique selling point: a feature that sets the game apart from its competitors."),
            T("Vertical slice", "a small part of the game finished to final quality, proving what the whole game will be like."),
            T("Wireframe", "a simple sketch of a screen's layout, without final art."),
        ]),
    ];

    private static GuideBlock H(string text) => new(GuideKind.Heading, [text]);
    private static GuideBlock P(string text) => new(GuideKind.Text, [text]);
    private static GuideBlock B(params string[] items) => new(GuideKind.Bullets, items);
    private static GuideBlock N(params string[] steps) => new(GuideKind.Steps, steps);
    private static GuideBlock T(string term, string text) => new(GuideKind.Term, [term, text]);
    private static GuideBlock X(string example) => new(GuideKind.Example, [example]);
}
