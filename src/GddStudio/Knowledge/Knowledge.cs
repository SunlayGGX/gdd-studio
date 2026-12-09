using GddStudio.Models;

namespace GddStudio.Knowledge;

/// <summary>One heading of a template. The prompt is asked in the form and kept as guidance when unanswered.</summary>
public sealed record Section(string Heading, string Prompt);

public sealed record Template(string Key, string Name, string StageKey, string Owner, string Purpose, Section[] Sections)
{
    public string StageName => StageKey.Length == 0 ? "General" : Catalog.Stage(StageKey).Name;
}

public sealed record Stage(string Key, string Name, string Summary, string[] Goals, string Gate);

/// <summary>What GDD Studio knows about the game production pipeline: stages, their exit gates and the documents each one needs.</summary>
public static class Catalog
{
    public static readonly Stage[] Stages =
    [
        new("concept", "Concept",
            "Find and validate the idea. A small team explores the vision, audience and market fit, and produces what is needed to win a greenlight.",
            ["Define the core idea, audience and player fantasy", "Check market fit and the competition", "Estimate scope, budget and team", "Secure a greenlight decision"],
            "Greenlight: stakeholders approve the pitch and fund pre-production."),
        new("preproduction", "Pre-production",
            "Prove the game is fun and buildable. Prototype the core loop, lock creative direction and technology, and plan production.",
            ["Prototype and validate the core loop", "Lock design, art, narrative and audio direction", "Choose technology and content pipelines", "Build a vertical slice", "Plan scope, schedule and budget"],
            "Vertical slice: a polished, representative slice proves the quality bar and pipelines; the production plan is approved."),
        new("production", "Production",
            "Build the game. The full team implements features and content from detailed specifications, milestone by milestone.",
            ["Implement features from approved specifications", "Produce levels, characters and assets", "Integrate UI, audio and narrative", "Track scope against milestones"],
            "Alpha: every feature is implemented and the game is playable end to end, even with placeholder content."),
        new("alpha", "Alpha",
            "Feature complete. Remaining work is content completion, balancing and bug fixing while testing scales up.",
            ["Freeze features", "Run structured QA and playtests", "Balance and tune", "Complete all content"],
            "Beta: content complete, all systems final, no known blocking bugs."),
        new("beta", "Beta",
            "Content complete. Polish, optimise, fix bugs, localise and prepare for platform certification.",
            ["Fix bugs and hit performance targets", "Localise and obtain age ratings", "Pass platform certification", "Prepare the launch"],
            "Gold: a release candidate passes certification and is approved for release."),
        new("release", "Release",
            "Ship the game. Coordinate the launch, store presence, marketing beats and day-one support.",
            ["Publish on every store", "Run the marketing and community plan", "Monitor launch health", "Ship day-one fixes"],
            "Launch: the game is live and stable on all target platforms."),
        new("postlaunch", "Post-launch",
            "Operate, support and learn. Update the game, run live operations and capture lessons for the next project.",
            ["Support players and fix issues", "Deliver updates and live content", "Track KPIs", "Run a post-mortem"],
            "Wrap-up: lessons are captured and shared, and the next project starts better."),
    ];

    public static readonly Template[] Templates =
    [
        // ---------- Concept ----------
        new("onepager", "High Concept One-Pager", "concept", "Creative director",
            "The whole game on one page. Used to align the team and to open every pitch conversation.",
        [
            S("Title and tagline", "Working title and a one-line hook that makes someone want to play."),
            S("High concept", "Describe the game in one or two sentences, e.g. \"X meets Y in a Z setting\"."),
            S("Genre and platforms", "Genre, sub-genre, camera, and the target platforms."),
            S("Target audience", "Who is the player? Age, tastes, play habits, and games they already love."),
            S("Player fantasy", "What does the player get to be or do that they can't in real life?"),
            S("Core loop", "The moment-to-moment actions the player repeats, and why they are rewarding."),
            S("Unique selling points", "Three features that set this game apart, as bullet points."),
            S("Comparable titles", "Two or three reference games and what you take from each."),
            S("Visual and audio direction", "The look and sound in a few words, with references."),
        ]),
        new("pitch", "Pitch Document", "concept", "Game director and producer",
            "Convinces stakeholders or a publisher to fund the game. Vision plus enough business sense to greenlight it.",
        [
            S("Vision", "What experience are we creating and why does it matter?"),
            S("Design pillars", "Three to five principles every design decision must respect."),
            S("Gameplay overview", "Core loop, key mechanics, and a typical play session."),
            S("Key features", "The features you will market, ordered by importance."),
            S("Target market", "Audience, market size, platforms, and price point."),
            S("Competition and differentiation", "Who else serves this audience and why players will choose us."),
            S("Business model", "Premium, free-to-play, subscription, DLC: how the game earns money."),
            S("Scope, team and budget", "Estimated team size, duration, and budget range."),
            S("Risks and mitigations", "The biggest creative, technical and market risks and how to reduce them."),
            S("Why us, why now", "What makes this team and this moment right for this game."),
        ]),
        new("market", "Competitive and Market Analysis", "concept", "Producer / business development",
            "Grounds the concept in reality: who plays this kind of game, what already exists and where the gap is.",
        [
            S("Market segment", "Genre, platform and region trends relevant to this game."),
            S("Audience personas", "Two or three player personas with motivations and habits."),
            S("Competitor analysis", "Key competitors with their strengths, weaknesses, sales and reviews."),
            S("Pricing and business models", "How comparable games are priced and monetised."),
            S("Opportunity", "The gap or underserved need this game addresses."),
            S("Market risks", "Saturation, timing, platform policy or audience risks."),
        ]),

        // ---------- Pre-production ----------
        new("gdd", "Game Design Document", "preproduction", "Lead game designer",
            "The master reference for what the game is. A living document kept current through production.",
        [
            S("Overview", "Vision, design pillars, genre, platforms and target audience."),
            S("Core gameplay", "The core loop, player goals, and what makes moment-to-moment play fun."),
            S("Mechanics and systems", "Each main mechanic and system, with links to detailed feature specs."),
            S("Controls", "Input mapping per platform and how controls feel."),
            S("Progression", "How the player grows: levels, unlocks, skills, difficulty curve."),
            S("Game world and setting", "Where and when the game happens, and the world's rules."),
            S("Story and narrative", "Premise, structure, and how story is delivered (see the narrative bible)."),
            S("Characters", "Playable characters, enemies and NPCs with their gameplay role."),
            S("Levels and content", "List of levels, modes and content with their purpose."),
            S("User interface", "HUD, menus and key screens (see the UI/UX specification)."),
            S("Art and audio direction", "Summary of the visual and audio style (see the art bible and audio design document)."),
            S("Monetisation", "Business model and in-game economy, if any."),
            S("Technical constraints", "Engine, performance targets and platform limits that shape design."),
            S("Open questions", "Undecided topics, owners and deadlines."),
        ]),
        new("artbible", "Art Bible / Style Guide", "preproduction", "Art director",
            "Defines the visual identity so every artist, in-house or outsourced, produces consistent work.",
        [
            S("Visual pillars", "Three to five words or principles that define the look."),
            S("Mood and references", "Mood boards and reference works, and what to take from each."),
            S("Colour palette", "Main palettes and what each colour communicates."),
            S("Shape language", "Shapes and silhouettes per faction, character type or zone."),
            S("Characters", "Proportions, level of detail, materials and costume rules."),
            S("Environments", "Architecture, props, vegetation, scale and composition rules."),
            S("Lighting and post-processing", "Time of day, lighting moods, colour grading and effects."),
            S("UI visual style", "Typography, iconography and UI colour rules."),
            S("Technical art constraints", "Polycount, texel density, texture sizes, shaders and naming conventions."),
            S("Do and don't", "Common mistakes to avoid, with examples."),
        ]),
        new("tdd", "Technical Design Document", "preproduction", "Technical director",
            "Explains how the game will be built: technology, architecture, pipelines and budgets.",
        [
            S("Engine and tools", "Engine, version, languages, middleware and in-house tools."),
            S("Target platforms and specs", "Minimum and recommended hardware, and platform constraints."),
            S("Architecture overview", "Main modules, how they communicate, and key design patterns."),
            S("Core systems", "Gameplay framework, physics, AI, animation, save system and others."),
            S("Content pipeline", "How assets go from tools to the build; formats and validation."),
            S("Networking and online services", "Multiplayer model, backend services, accounts, if any."),
            S("Performance budgets", "Frame rate, memory, load times, draw calls and download size targets."),
            S("Third-party SDKs and licences", "Every external dependency and its licence."),
            S("Build, CI and branching", "How builds are produced, tested and versioned."),
            S("Technical risks", "Unknowns, research spikes, and fallback plans."),
        ]),
        new("narrative", "Narrative / Story Bible", "preproduction", "Narrative director",
            "The single source of truth for story, world and characters so writing stays consistent.",
        [
            S("Premise", "The story in a paragraph: who wants what, and what stands in the way."),
            S("Themes and tone", "What the story is really about and how it should feel."),
            S("World and lore", "History, factions, geography and rules of the world."),
            S("Main characters", "Protagonist, antagonist and key characters with their arcs."),
            S("Story structure", "Acts or chapters with their main beats."),
            S("Player agency", "Choices, branching and how gameplay and story connect."),
            S("Narrative delivery", "Cutscenes, dialogue, environmental storytelling, collectibles."),
            S("Writing style guide", "Voice, vocabulary, dialogue length and naming rules."),
            S("Glossary", "Names, places and terms with their spelling and meaning."),
        ]),
        new("prodplan", "Production Plan", "preproduction", "Executive producer",
            "Turns the design into a plan: scope, milestones, team, budget and risks.",
        [
            S("Scope", "What is in, what is out, and what is a stretch goal."),
            S("Milestones", "Key milestones (vertical slice, alpha, beta, gold) with dates and deliverables."),
            S("Team and roles", "Team structure, headcount over time, and responsibilities."),
            S("Budget", "Cost breakdown by department, outsourcing and contingency."),
            S("Dependencies and outsourcing", "External partners, vendors and their deliverables."),
            S("Risk register", "Risks with probability, impact, owner and mitigation."),
            S("Process and tools", "Methodology, meetings, task tracking and communication tools."),
            S("Definition of done", "When a feature, asset or milestone is considered finished."),
        ]),
        new("prototype", "Prototype Brief and Report", "preproduction", "Game designer",
            "Frames a prototype around one question, then records what was learned and the decision taken.",
        [
            S("Question to answer", "The hypothesis this prototype must prove or disprove."),
            S("Scope", "What will be built, and what deliberately will not."),
            S("Success criteria", "Measurable signs that the answer is yes."),
            S("What was built", "Description of the prototype, build link and time spent."),
            S("Playtest findings", "What testers did, felt and said."),
            S("Decision", "Keep, iterate or kill, and the next steps."),
        ]),

        // ---------- Production ----------
        new("featurespec", "Feature / System Specification", "production", "Systems designer",
            "Specifies one feature precisely enough for engineers, artists and QA to build and test it.",
        [
            S("Summary", "What the feature is and why it exists, in a few sentences."),
            S("Player experience", "What the player wants to do and how it should feel."),
            S("Detailed rules", "Step-by-step behaviour, formulas and conditions."),
            S("Controls and inputs", "Inputs involved, per platform."),
            S("Tuning values", "Every tweakable variable with its default value and range."),
            S("States and edge cases", "States, transitions, failure cases and interruptions."),
            S("Feedback", "UI, animation, VFX and audio feedback for each action."),
            S("Dependencies", "Other systems, content and tools this feature needs."),
            S("Acceptance criteria", "Testable statements QA uses to validate the feature."),
            S("Telemetry", "Events and metrics to track how players use it."),
        ]),
        new("level", "Level Design Document", "production", "Level designer",
            "Describes one level: its purpose, flow, encounters and pacing.",
        [
            S("Level overview", "Name, place in the game, expected play time and difficulty."),
            S("Objectives", "Main and optional objectives for the player."),
            S("Narrative context", "What happens in the story here and why the player is here."),
            S("Layout and flow", "Map description, critical path, branches and landmarks."),
            S("Gameplay beats and pacing", "Sequence of beats: exploration, combat, puzzles, rest."),
            S("Encounters", "Enemies, placements and intended challenge."),
            S("Items and rewards", "Pickups, secrets and rewards, and where they are."),
            S("Mood, art and audio notes", "Lighting, atmosphere, music and key visuals."),
            S("Metrics", "Critical path length, play time targets, and test results."),
        ]),
        new("character", "Character Design Sheet", "production", "Character designer",
            "Defines one character for design, art, animation, audio and writing.",
        [
            S("Identity", "Name, role in the game, and a one-line description."),
            S("Backstory", "Where the character comes from and what drives them."),
            S("Personality", "Traits, quirks, fears and how they treat others."),
            S("Visual description", "Silhouette, costume, colours and key features, with references."),
            S("Gameplay role", "Abilities, moveset, stats and how the player interacts with them."),
            S("Relationships", "Ties to other characters and factions."),
            S("Voice and dialogue", "Voice type, speech patterns and sample lines."),
            S("Animation list", "Required animations and their priority."),
        ]),
        new("uiux", "UI/UX Specification", "production", "UX designer",
            "Defines how players navigate and understand the game: screens, flows, HUD and accessibility.",
        [
            S("UX goals", "What the interface must make easy, and for whom."),
            S("Screen flow", "Navigation between screens, from boot to gameplay and back."),
            S("Screens", "Each screen with its purpose, elements and actions."),
            S("HUD", "Information shown during play, its priority and position."),
            S("Input and navigation", "Mouse, keyboard, controller and touch behaviour."),
            S("Accessibility", "Subtitles, remapping, colour-blind modes, text size and other options."),
            S("Feedback and animation", "Transitions, sounds and responsiveness rules."),
            S("Localisation constraints", "Text expansion, fonts and right-to-left support."),
        ]),
        new("audio", "Audio Design Document", "production", "Audio director",
            "Sets the sound direction and the list of audio content and systems.",
        [
            S("Audio vision", "How the game should sound and how audio supports the pillars."),
            S("Music", "Style, instrumentation, adaptive music rules and track list."),
            S("Sound effects", "SFX categories, priorities and style."),
            S("Voice-over", "Casting, line count, languages and recording plan."),
            S("Mixing and middleware", "Middleware, buses, ducking and loudness targets."),
            S("Technical budgets", "Memory, streaming, voice limits and formats."),
        ]),
        new("economy", "Economy and Monetisation Design", "production", "Economy designer",
            "Designs currencies, sources and sinks, progression pacing and, if any, monetisation.",
        [
            S("Business model", "How the game earns money and why it suits the audience."),
            S("Currencies and resources", "Each currency, how it is earned and what it buys."),
            S("Sources and sinks", "Where value enters and leaves the economy, with rates."),
            S("Progression curves", "XP, cost and reward curves, with target times."),
            S("Store and offers", "Items, bundles, prices and rotation."),
            S("Ethics and regulation", "Loot box rules, minors, spending limits and transparency."),
            S("KPIs", "Retention, conversion and revenue metrics to watch."),
        ]),

        // ---------- Alpha ----------
        new("qaplan", "QA Test Plan", "alpha", "QA lead",
            "Defines how the game is tested: scope, strategy, hardware matrix and bug process.",
        [
            S("Scope", "Features, modes and platforms covered by this plan."),
            S("Test strategy", "Functional, regression, compatibility, performance and other testing."),
            S("Hardware and platform matrix", "Devices and configurations to cover."),
            S("Test areas", "Main test suites and where their cases live."),
            S("Bug severity and priority", "Definitions of each level, with examples."),
            S("Entry and exit criteria", "When testing starts and when a milestone passes."),
            S("Tools and reporting", "Bug tracker, build delivery and reporting cadence."),
            S("Schedule", "Test phases aligned with milestones."),
        ]),
        new("playtest", "Playtest Report", "alpha", "User researcher / designer",
            "Records a playtest session and turns observations into prioritised actions.",
        [
            S("Goals", "What this playtest set out to learn."),
            S("Participants", "Number of players, profiles and recruitment."),
            S("Build and setup", "Build version, platform, duration and method."),
            S("Key observations", "What players did and said, with quotes."),
            S("Metrics", "Completion rates, times, deaths, survey scores."),
            S("Issues by priority", "Problems found, ordered by severity."),
            S("Recommendations", "Proposed changes with owners."),
        ]),

        // ---------- Beta ----------
        new("cert", "Certification and Compliance Checklist", "beta", "Release manager",
            "Tracks everything needed to pass platform certification and legal compliance.",
        [
            S("Platforms and submissions", "Each platform, submission dates and contacts."),
            S("Platform requirements", "TRC, TCR, Lotcheck and store guidelines, with status."),
            S("Age ratings", "ESRB, PEGI, USK, CERO, IARC: submissions and results."),
            S("Legal and privacy", "EULA, privacy policy, GDPR, COPPA and data handling."),
            S("Accessibility compliance", "Required and recommended accessibility features."),
            S("Third-party licences", "Credits and licence obligations for every dependency."),
            S("Open issues", "Known failures and the plan to fix them."),
        ]),
        new("loc", "Localisation Kit", "beta", "Localisation manager",
            "Gives translators and vendors everything needed to localise the game well.",
        [
            S("Target languages", "Languages, regions and the level of localisation for each."),
            S("Content volume", "Word count for text and voice, per type."),
            S("Glossary and style", "Key terms, names not to translate, tone per language."),
            S("Context for translators", "Characters, situations and screenshots for tricky strings."),
            S("Technical constraints", "String length limits, variables, fonts and encoding."),
            S("Voice-over localisation", "Languages dubbed, casting and lip-sync rules."),
            S("Pipeline and schedule", "File formats, hand-off, review (LQA) and deadlines."),
        ]),

        // ---------- Release ----------
        new("launch", "Launch Plan", "release", "Marketing lead / producer",
            "Coordinates everything that has to happen around release day.",
        [
            S("Launch date and regions", "Date, time, regions and platforms."),
            S("Store presence", "Store pages, capsules, trailers, screenshots and descriptions."),
            S("Marketing beats", "Announcements, trailers and events leading to launch."),
            S("Community and creators", "Community channels, influencer and press outreach, press kit."),
            S("Day-one patch and support", "Known issues, patch plan and player support."),
            S("Launch monitoring", "Who watches what on launch day, and escalation."),
            S("Success metrics", "Sales, wishlist conversion, reviews and other targets."),
        ]),

        // ---------- Post-launch ----------
        new("liveops", "LiveOps Roadmap", "postlaunch", "LiveOps producer",
            "Plans the life of the game after launch: updates, events and community.",
        [
            S("Goals and KPIs", "Retention, engagement and revenue goals."),
            S("Content cadence", "Rhythm of updates, seasons and patches."),
            S("Events calendar", "Planned events with dates and rewards."),
            S("Roadmap", "Upcoming features and content per quarter."),
            S("Community feedback loop", "How feedback is collected and turned into changes."),
            S("Operations", "Servers, monitoring, incident response and support."),
        ]),
        new("postmortem", "Post-mortem", "postlaunch", "Producer, with the whole team",
            "Captures what went right, what went wrong and what to do differently next time.",
        [
            S("Project summary", "What was made, by whom, in how long, with what budget."),
            S("Goals versus results", "What we planned and what actually happened."),
            S("What went right", "Practices and decisions to keep."),
            S("What went wrong", "Problems, their causes and their impact."),
            S("Key metrics", "Sales, reviews, schedule and budget figures."),
            S("Lessons learned", "Concrete lessons for future projects."),
            S("Action items", "Changes to make, with owners."),
        ]),

        new("blank", "Blank Document", "", "Anyone",
            "An empty document for anything the templates don't cover: meeting notes, research, decisions.", []),
    ];

    public static Stage Stage(string key) => Stages.FirstOrDefault(s => s.Key == key) ?? Stages[0];

    public static Template Template(string key) => Templates.FirstOrDefault(t => t.Key == key) ?? Templates[^1];

    public static IEnumerable<Template> TemplatesFor(string stageKey) => Templates.Where(t => t.StageKey == stageKey);

    public static readonly DocStatus[] Statuses = Enum.GetValues<DocStatus>();

    public static string StatusText(DocStatus s) => s switch
    {
        DocStatus.InReview => "In review",
        _ => s.ToString(),
    };

    private static Section S(string heading, string prompt) => new(heading, prompt);
}
