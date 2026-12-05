using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The sections of the group icon picker, in picker order (CLAUDE.md §2.81): every icon belongs to one, and the picker
/// lists the icons under their sections' headings while its search box is empty.
/// </summary>
/// <remarks>
/// Never stored: a group keeps only its glyph, so sections can be reordered or renamed freely. The order here is the
/// picker's (<see cref="GroupIconCatalog.Sections"/>), and <see cref="GroupIconCatalog.All"/> lists the icons section by
/// section in this order (a test checks).
/// </remarks>
public enum GroupIconSection
{
    /// <summary>Marks and states: stars, hearts, flags, check marks, warnings, questions.</summary>
    Marks,

    /// <summary>Time and tasks: calendars, clocks, reminders, lists, notes, workflows.</summary>
    Time,

    /// <summary>Work and study: documents, folders, books, writing, research, charts, numbers.</summary>
    Work,

    /// <summary>People and talk: people, contacts, accounts, mail, messages, calls, meetings.</summary>
    People,

    /// <summary>Home and life: home, shopping, money, health, nature, chores, fun and games.</summary>
    Life,

    /// <summary>Media and art: photos, video, TV, music, podcasts, art, colors.</summary>
    Media,

    /// <summary>Tech and devices: code, apps, devices, networks, files, storage, security.</summary>
    Tech,

    /// <summary>Travel and places: travel, cars and transit, maps, buildings.</summary>
    Places,
}

/// <summary>
/// One choice in the group icon picker: a Segoe Fluent Icons glyph, the name it suggests, the section it is listed under,
/// and the words the picker's search finds it by.
/// </summary>
/// <param name="Glyph">The icon character (Private Use Area; see <see cref="ClipGroup.IsValidGlyph"/>).</param>
/// <param name="Name">
/// Friendly name in English, translated where it is shown (<c>UiText.Translate</c>): the button's tooltip and accessible
/// name, and the group's name when the user types none, so it is unique among the icons in every language (a test checks).
/// </param>
/// <param name="Section">The picker section the icon is listed under.</param>
/// <param name="Keywords">
/// Search words, comma-separated, in English and translated where searched (<see cref="GroupIconSearch"/>): what people
/// would type to find the icon besides its name ("cafe, cup, drink" for a coffee cup). Never shown; each is a catalog
/// string, keyed by its English text, so changing one changes its key (CLAUDE.md §4).
/// </param>
public sealed record GroupIcon(string Glyph, string Name, GroupIconSection Section, string Keywords);

/// <summary>
/// The icons offered for groups, in picker order, section by section: a curated set of Segoe Fluent Icons glyphs whose
/// shapes were checked by rendering the font (2026-09-25, and the 128 added on 2026-12-05; Windows 11 25H2
/// <c>SegoeIcons.ttf</c> 1.56).
/// </summary>
/// <remarks>
/// <para>
/// Curated rather than the whole font: the font has 1,574 glyphs, most of them UI chrome (battery levels, signal bars,
/// arrows, keyboard layouts, variants of one shape) that make no sense as a collection icon and bury the useful ones.
/// 192 since 2026-12-05 (CLAUDE.md §2.81: the owner's "x3"; 64 until then), about as many strong, distinct shapes as
/// the font holds.
/// </para>
/// <para>
/// Code points are escapes, never raw characters: Private Use Area characters are invisible in editors and diffs. Each
/// line's comment says what the glyph looks like. Every glyph added on 2026-12-05 is also in Windows 10's Segoe MDL2 Assets
/// (the fallback of <c>SymbolThemeFontFamily</c>; checked against Microsoft's list of both fonts), so a group's icon
/// survives on older systems; of the earlier 64, Later's clock is Windows 11's only.
/// </para>
/// <para>
/// The first two stay Star and Heart: tests take them as two distinct glyphs, and Star is <see cref="Default"/>.
/// </para>
/// </remarks>
public static class GroupIconCatalog
{
    /// <summary>Icon for a group created without choosing (e.g. by a script); also the first picker entry.</summary>
    public static GroupIcon Default => All[0];

    /// <summary>All icons in picker order, section by section (unique glyphs, unique names).</summary>
    public static IReadOnlyList<GroupIcon> All { get; } =
    [
        // Marks & status
        .. Section(GroupIconSection.Marks,
        [
            ("\uE734", "Star", "favorite, starred, best, top, rating, important, highlight"), // a star outline
            ("\uEB51", "Heart", "love, like, favorite, care, romance, valentine"), // a heart outline
            ("\uE735", "Favorites", "favourite, starred, best, top, pick, gold star, filled star"), // a filled star
            ("\uE8E1", "Liked", "like, thumbs up, approve, good, yes, upvote"), // a thumbs-up
            ("\uE8DF", "Reviews", "rating, opinion, thumbs, like, dislike, pros, cons, verdict"), // a thumbs-up next to a thumbs-down
            ("\uE7C1", "Flag", "flagged, mark, follow up, priority, report, banner"), // a flag
            ("\uE8EC", "Tag", "label, tagged, category, price, sticker"), // a price tag
            ("\uE718", "Pin", "pinned, keep, stick, pushpin, fixed"), // a pushpin
            ("\uEC1B", "Badges", "badge, award, police, sheriff, emblem, rank, achievement"), // a badge shield
            ("\uEB95", "Certificates", "certificate, diploma, award, license, credential, qualification"), // a certificate with a ribbon
            ("\uF272", "Goals", "target, aim, objective, bullseye, focus, mission, okr"), // a target with an arrow
            ("\uE8C9", "Important", "exclamation, critical, must, key, essential, attention"), // an exclamation mark
            ("\uE781", "Urgent", "alarm, siren, emergency, asap, alert, now"), // a flashing siren
            ("\uE7BA", "Warning", "caution, danger, alert, risk, careful, triangle"), // a warning triangle
            ("\uE946", "Info", "information, about, details, help, facts"), // an i in a circle
            ("\uE9CE", "Questions", "question mark, ask, faq, unknown, doubt, help"), // a question mark in a circle
            ("\uEA91", "Thoughts", "think, thinking, idea, dream, wonder, mind, bubble"), // a thought bubble
            ("\uE73E", "Done", "check, checked, finished, complete, ok, yes, tick"), // a check mark
            ("\uEA39", "Rejected", "no, declined, denied, cancel, wrong, error, x"), // an X in a circle
            ("\uECE4", "Blocked", "block, stop, forbidden, banned, no entry, disabled"), // a no-entry sign
            ("\uE728", "Watchlist", "watch, track, follow, wishlist, monitor, keep an eye"), // a star beside a list
            ("\uECAD", "Hot", "fire, flame, trending, popular, spicy, burn, calories"), // a flame
            ("\uE945", "Quick", "fast, lightning, flash, speed, instant, energy"), // a lightning bolt
            ("\uF4A5", "Magic", "sparkle, sparkles, ai, special, wow, shine, wand"), // sparkles
            ("\uEA24", "Beta", "test, testing, preview, experimental, greek, alpha"), // the Greek letter beta
        ]),

        // Time & tasks
        .. Section(GroupIconSection.Time,
        [
            ("\uE787", "Calendar", "date, day, month, agenda, planner, events, appointments"), // a calendar
            ("\uEC92", "Schedule", "timetable, agenda, appointment, plan, booking, deadline, time"), // a calendar with a clock
            ("\uE917", "Later", "clock, time, wait, someday, postpone, read later, hour"), // a clock
            ("\uEA8F", "Reminders", "bell, notification, alert, remind, ring, alarm"), // a bell
            ("\uE916", "Timers", "stopwatch, timer, countdown, duration, race, pomodoro"), // a stopwatch
            ("\uE81C", "History", "past, recent, back, log, previous, undo"), // a clock with a back arrow
            ("\uE706", "Day", "sun, sunny, morning, daytime, light, summer, bright"), // a sun
            ("\uE708", "Night", "moon, evening, dark, sleep, bedtime, late"), // a moon
            ("\uF0E3", "Tasks", "to do, todo, assignment, chores, jobs, work items"), // a clipboard with lines
            ("\uE9D5", "Checklists", "check list, ticks, steps, items, inspection"), // a list with check marks
            ("\uE8FD", "Lists", "list, bullets, items, points, outline"), // a bulleted list
            ("\uE70B", "Notes", "note, sticky, post-it, memo, jot, scratch"), // a sticky note
            ("\uE98F", "In progress", "wip, work in progress, ongoing, under way, pending, cone"), // a traffic cone
            ("\uEF90", "Workflows", "flow, process, steps, pipeline, diagram, nodes"), // connected boxes
            ("\uE9F5", "Automation", "gears, automatic, scripts, processes, cogs, machine"), // two gears
            ("\uE895", "Sync", "synchronize, refresh, update, reload, cycle, repeat"), // two circling arrows
        ]),

        // Work & study
        .. Section(GroupIconSection.Work,
        [
            ("\uE821", "Work", "job, office, business, briefcase, career, company"), // a briefcase
            ("\uE838", "Projects", "project, open folder, files, assignments, portfolio"), // an open folder
            ("\uE8A5", "Documents", "document, doc, file, page, paper"), // a page
            ("\uE8B7", "Folder", "folders, directory, files, collection"), // a folder
            ("\uEC25", "Personal", "private, me, my, own, profile, my files"), // a folder with a person
            ("\uE7B8", "Archive", "box, storage, old, backup, keep, stored"), // a storage box
            ("\uF012", "Compressed", "zip, zipped, archive, rar, 7z, packed, compress"), // a zipped file
            ("\uE723", "Attachments", "attach, paperclip, clip, attached, files"), // a paperclip
            ("\uEA90", "PDFs", "pdf, acrobat, print, ebook, document"), // a PDF file
            ("\uE8A6", "Confidential", "secret, private, classified, sensitive, nda, locked document"), // a page with a lock
            ("\uF28B", "Approved", "approval, accepted, signed off, verified, certified"), // a page with a check badge
            ("\uEF3F", "Signatures", "sign, signature, autograph, contract, signing"), // a signature pad
            ("\uE8FE", "Scans", "scan, scanner, scanned, copy, photocopy"), // a scanner
            ("\uE70F", "Drafts", "draft, edit, pencil, write, sketch, unfinished"), // a pencil
            ("\uEDFB", "Writing", "write, pen, fountain pen, author, essay, blog, ink"), // a fountain pen nib
            ("\uE9B1", "Quotes", "quote, quotation, citation, saying, cite, words"), // quotation marks
            ("\uE8D2", "Fonts", "font, typography, typeface, text, letters, type"), // two letter As
            ("\uF2B7", "Languages", "language, translate, translation, foreign, words, locale"), // the letter A next to a character
            ("\uE82D", "Books", "book, novel, dictionary, ebook, reading"), // a closed book
            ("\uE8F1", "Library", "books, shelf, bookshelf, collection, references"), // books on a shelf
            ("\uE736", "Reading", "read, open book, article, study, reading list"), // an open book
            ("\uE7BE", "Learning", "learn, education, school, study, course, graduation, class"), // a graduation cap
            ("\uE82F", "Ideas", "idea, lightbulb, bulb, inspiration, brainstorm, tips"), // a light bulb
            ("\uE721", "Research", "search, find, magnifier, investigate, look up, explore"), // a magnifying glass
            ("\uE8AE", "Whiteboard", "board, easel, flip chart, brainstorm, sketch, plan"), // a board on an easel
            ("\uE95D", "Presentations", "presentation, slides, projector, deck, talk, powerpoint"), // a projector
            ("\uE9F9", "Reports", "report, analytics, summary, results"), // a page with a bar chart
            ("\uEB05", "Charts", "chart, pie, pie chart, graph, share, proportion"), // a pie chart
            ("\uE9D2", "Statistics", "stats, graph, data, analytics, area chart, numbers"), // an area chart
            ("\uEAFC", "Trends", "trend, growth, rising, increase, up, market, stocks"), // an arrow trending up
            ("\uF246", "Dashboards", "dashboard, overview, panels, widgets, metrics, kpi"), // a dashboard of panels
            ("\uE8EF", "Numbers", "calculator, math, count, sums, figures, budget"), // a calculator
            ("\uF0B4", "Math", "mathematics, geometry, protractor, angle, formula, school"), // a protractor
            ("\uEB3C", "Drafting", "design, blueprint, ruler, triangle, architecture, plans"), // a ruler and a pencil
            ("\uE71C", "Filters", "filter, funnel, sort, criteria, refine"), // a funnel
        ]),

        // People & talk
        .. Section(GroupIconSection.People,
        [
            ("\uE716", "People", "users, group, friends, members, crowd, everyone"), // two people
            ("\uE77B", "Person", "user, me, profile, contact, account, individual"), // a person
            ("\uE902", "Team", "teams, group, colleagues, coworkers, squad, staff"), // three people
            ("\uEBDA", "Family", "parents, kids, children, relatives, household"), // a family
            ("\uF1AD", "Community", "together, members, club, insiders, fans, social"), // people joined by hearts
            ("\uE779", "Contacts", "contact, card, address, phone numbers, business card"), // a contact card
            ("\uE780", "Address book", "addresses, phonebook, directory, contacts list"), // a book with a person
            ("\uE910", "Accounts", "account, email address, login, username, handle, at"), // an at sign
            ("\uF427", "IDs", "id, badge, identity, passport, card, name tag"), // an ID badge
            ("\uE7EF", "Admins", "admin, administrator, owner, moderator, manager"), // a person with a shield
            ("\uE776", "Accessibility", "accessible, a11y, ease of access, disability, inclusive"), // a person with arms spread
            ("\uE715", "Mail", "email, e-mail, letter, inbox, envelope, message"), // an envelope
            ("\uE724", "Sent", "send, outgoing, paper plane, outbox, delivered"), // a paper plane
            ("\uE8CA", "Replies", "reply, answer, respond, response"), // an envelope with a reply arrow
            ("\uE8BD", "Messages", "message, sms, text, chat bubble"), // a speech bubble with lines
            ("\uE8F2", "Chat", "chats, conversation, talk, discussion, messenger"), // two speech bubbles
            ("\uE90A", "Comments", "comment, remark, note, reply, discussion"), // a speech bubble
            ("\uED15", "Feedback", "opinion, suggestion, survey, complaint, review"), // a person with a speech bubble
            ("\uE717", "Phone", "call, telephone, number, dial, mobile"), // a phone handset
            ("\uF715", "Calls", "call, voice, ringing, phone call, voip"), // a ringing phone
            ("\uE8AA", "Video calls", "video call, video chat, facetime, zoom, conference"), // a play button in a speech bubble
            ("\uE8B8", "Meetings", "meeting, webcam, camera, conference, interview, teams"), // a webcam
            ("\uE95B", "Support", "help desk, headset, customer service, call center, assistance"), // a headset
            ("\uE789", "Announcements", "announce, megaphone, news, broadcast, marketing, promo"), // a megaphone
            ("\uE72D", "Shared", "share, sharing, forward, export, public"), // a box with an arrow out
        ]),

        // Home & life
        .. Section(GroupIconSection.Life,
        [
            ("\uE80F", "Home", "house, household, family, personal, rent, apartment"), // a house
            ("\uE7BF", "Shopping", "cart, buy, store, shop, purchase, order"), // a shopping cart
            ("\uE719", "Stores", "shop, bag, shopping bag, retail, mall, brand"), // a shopping bag
            ("\uEC09", "Groceries", "food, vegetables, supermarket, market, produce, shopping list"), // a bag of groceries
            ("\uEC32", "Coffee", "cafe, cup, drink, mug, espresso, tea, break"), // a cup
            ("\uF133", "Gifts", "gift, present, birthday, surprise, wishlist, holiday"), // an open gift box
            ("\uE8C7", "Payments", "pay, credit card, card, bills, money, subscription"), // a credit card
            ("\uE825", "Bank", "banking, finance, money, account, savings, loan"), // a bank building
            ("\uEC5B", "Receipts", "receipt, invoice, bill, expenses, purchase, tax"), // a receipt printer
            ("\uF540", "Vault", "safe, secure, valuables, money, lock box, treasure"), // a safe
            ("\uE95E", "Health", "medical, doctor, heart rate, fitness, wellbeing, hospital"), // a heart with a pulse
            ("\uE805", "Exercise", "walk, walking, fitness, sport, gym, workout, steps, run"), // a person walking
            ("\uE8BE", "Nature", "leaf, plant, green, outdoors, eco, tree, environment"), // a leaf
            ("\uEC0A", "Garden", "gardening, plants, leaves, sustainable, recycle, grow"), // two leaves
            ("\uEB42", "Water", "drop, drink, hydration, rain, liquid, ocean"), // a water drop
            ("\uEA99", "Cleaning", "clean, broom, sweep, chores, tidy, housework"), // a broom
            ("\uE8C6", "Crafts", "craft, scissors, cut, diy, sewing, hobby"), // scissors
            ("\uE76E", "Fun", "smile, happy, emoji, joy, entertainment"), // a smiling face
            ("\uE899", "Jokes", "joke, funny, laugh, humor, lol, meme"), // a laughing face
            ("\uF4A9", "GIFs", "gif, animation, animated, meme, reaction"), // a GIF label
            ("\uE7FC", "Games", "gaming, controller, play, console, xbox, playstation"), // a game controller
            ("\uEA86", "Puzzles", "puzzle, jigsaw, riddle, brain teaser, pieces"), // a jigsaw piece
        ]),

        // Media & art
        .. Section(GroupIconSection.Media,
        [
            ("\uE722", "Camera", "photo, picture, shoot, lens, snapshot"), // a camera
            ("\uE91B", "Photos", "photo, picture, image, gallery, pictures"), // a picture
            ("\uF406", "Snips", "snip, screenshot, screen capture, clipping, crop"), // scissors on a screen
            ("\uE714", "Video", "videos, film, record, clip, camcorder, youtube"), // a video camera
            ("\uE8B2", "Movies", "movie, film, cinema, theater, netflix"), // a film frame
            ("\uE954", "TV", "television, tv shows, series, set-top box, channels"), // a TV box
            ("\uE93E", "Live", "streaming, broadcast, live stream, radio, on air"), // broadcast waves
            ("\uEC4F", "Music", "song, note, tune, melody, audio, spotify"), // a music note
            ("\uE93C", "Albums", "album, record, cd, vinyl, disc"), // a record in a sleeve
            ("\uE90B", "Playlists", "playlist, songs, tracks, queue, mix"), // a list with a music note
            ("\uE720", "Podcasts", "podcast, microphone, mic, voice, record, audio"), // a microphone
            ("\uE7F6", "Headphones", "headphone, listen, audio, music, earphones, sound"), // headphones
            ("\uE771", "Art", "paint, brush, drawing, artist, creative"), // a paintbrush
            ("\uE790", "Design", "palette, colors, ui, ux, style, creative"), // a paint palette
            ("\uEF3C", "Colors", "color, colour, eyedropper, picker, hex, rgb, paint"), // an eyedropper
            ("\uE7E6", "Highlights", "highlight, highlighter, marker, emphasis, important text"), // a highlighter
        ]),

        // Tech & devices
        .. Section(GroupIconSection.Tech,
        [
            ("\uE943", "Code", "programming, developer, source, brackets, script, json"), // curly braces
            ("\uE756", "Terminal", "command line, console, shell, cmd, powershell, bash, prompt"), // a command window
            ("\uEBE8", "Bugs", "bug, issue, error, defect, debug, insect"), // a bug
            ("\uEC7A", "Dev tools", "developer tools, debugging, inspect, sdk, devtools"), // pliers and a screwdriver
            ("\uECAA", "Apps", "app, applications, programs, software, tiles"), // app tiles
            ("\uEE94", "Databases", "database, db, sql, data, storage, tables"), // a cylinder
            ("\uE81E", "Layers", "layer, stack, levels, map layers, design layers"), // stacked layers
            ("\uE9E9", "Adjustments", "adjust, sliders, controls, tuning, mixer, equalizer, options"), // sliders
            ("\uE713", "Settings", "gear, preferences, options, configuration, config, setup"), // a gear
            ("\uE90F", "Tools", "tool, wrench, repair, fix, maintenance, utilities"), // a wrench
            ("\uE99A", "Bots", "bot, robot, ai, automation, assistant, chatbot"), // a robot
            ("\uE7F8", "Laptop", "computer, notebook, pc, macbook, device"), // a laptop
            ("\uE977", "PC", "computer, desktop, tower, workstation"), // a tower and a monitor
            ("\uE7F4", "Screen", "monitor, display, tv, desktop, screen share"), // a monitor
            ("\uE8EA", "Mobile", "phone, smartphone, cell, iphone, android, cellphone"), // a smartphone
            ("\uE950", "Hardware", "chip, cpu, processor, electronics, circuit, component"), // a chip
            ("\uE749", "Printing", "print, printer, paper, documents, hard copy"), // a printer
            ("\uF119", "VR", "virtual reality, headset, goggles, metaverse, ar, oculus"), // a VR headset
            ("\uF22C", "Smart home", "iot, internet of things, hub, connected, automation, sensors"), // connected nodes
            ("\uE968", "Network", "networking, lan, server, ethernet, infrastructure"), // a computer on a network
            ("\uE701", "Wi-Fi", "wifi, wireless, internet, signal, hotspot, connection"), // Wi-Fi waves
            ("\uE774", "Web", "internet, browser, website, online, globe, www"), // a globe
            ("\uE909", "World", "earth, globe, international, global, planet, map"), // the Earth
            ("\uE71B", "Links", "link, url, chain, hyperlink, address, bookmark"), // a chain link
            ("\uE753", "Cloud", "online, storage, sync, onedrive, dropbox, weather"), // a cloud
            ("\uE898", "Uploads", "upload, send up, share, publish, upward arrow"), // an arrow up to a line
            ("\uE896", "Downloads", "download, save, get, install, files"), // an arrow down to a line
            ("\uE74E", "Saved", "save, floppy, disk, keep, stored, saved items"), // a floppy disk
            ("\uE77F", "Clips", "clipboard, paste, copy, copied, snippets, clipboard history"), // a clipboard
            ("\uE74D", "Trash", "delete, bin, recycle bin, garbage, remove, junk, rubbish"), // a trash can
            ("\uE88E", "USB", "flash drive, thumb drive, stick, storage, memory stick"), // a USB flash drive
            ("\uE7E8", "Power", "on off, power button, energy, shutdown, battery"), // a power button
            ("\uEC4A", "Performance", "speed, speedometer, fast, gauge, benchmark, optimize"), // a speed gauge
            ("\uE9D9", "Monitoring", "monitor, diagnostics, health, pulse, uptime, status"), // a pulse on a monitor
            ("\uEA18", "Security", "shield, protection, secure, safety, antivirus, defense"), // a shield
            ("\uE72E", "Private", "lock, locked, secret, privacy, padlock, hidden"), // a padlock
            ("\uE8D7", "Keys", "key, password, access, permissions, credentials, login"), // a key
            ("\uE928", "Fingerprints", "fingerprint, biometric, touch id, identity, unlock"), // a fingerprint
            ("\uE730", "Threats", "threat, hacked, virus, malware, attack, breach"), // a shield with an exclamation mark
            ("\uED14", "QR codes", "qr, barcode, scan code, code, ticket"), // a QR code
        ]),

        // Travel & places
        .. Section(GroupIconSection.Places,
        [
            ("\uE709", "Travel", "trip, flight, airplane, plane, vacation, holiday, airport"), // an airplane
            ("\uE804", "Car", "cars, drive, driving, vehicle, auto, road trip"), // a car
            ("\uE7C0", "Trains", "train, rail, railway, subway, metro, tram, commute"), // a train
            ("\uE806", "Buses", "bus, coach, public transport, transit, commute"), // a bus
            ("\uE7E3", "Boats", "boat, ship, ferry, cruise, sea, sailing"), // a ship
            ("\uEF31", "Traffic", "traffic light, roads, driving, stop, signal, commute"), // a traffic light
            ("\uE811", "Parking", "park, parking lot, car, garage, spot"), // a parked car
            ("\uE816", "Directions", "direction, route, navigation, way, turn, gps"), // a road sign with an arrow
            ("\uECAF", "Map pins", "map, pin, location, place, marker, destination"), // a map pin
            ("\uE81D", "Places", "place, location, spot, here, address, nearby"), // a location target
            ("\uEC06", "City", "cities, town, urban, downtown, buildings, skyline"), // city buildings
            ("\uEC07", "Office", "building, workplace, headquarters, company, tower"), // an office building
            ("\uE822", "Construction", "builders, building site, renovation, roadwork, workers"), // workers digging
        ]),
    ];

    /// <summary>The picker's sections in picker order (every member of <see cref="GroupIconSection"/>).</summary>
    public static IReadOnlyList<GroupIconSection> Sections { get; } = Enum.GetValues<GroupIconSection>();

    /// <summary>
    /// A section's heading in English, translated where it is shown (<c>UiText.Translate</c>).
    /// </summary>
    /// <param name="section">A picker section.</param>
    /// <returns>The heading, e.g. "Marks &amp; status".</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="section"/> is not a member of the enum.</exception>
    public static string TitleOf(GroupIconSection section) => section switch
    {
        GroupIconSection.Marks => "Marks & status",
        GroupIconSection.Time => "Time & tasks",
        GroupIconSection.Work => "Work & study",
        GroupIconSection.People => "People & talk",
        GroupIconSection.Life => "Home & life",
        GroupIconSection.Media => "Media & art",
        GroupIconSection.Tech => "Tech & devices",
        GroupIconSection.Places => "Travel & places",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Not a section of the icon picker."),
    };

    /// <summary>
    /// The catalog name of a glyph, e.g. to prefill the name box when the user picks an icon.
    /// </summary>
    /// <param name="glyph">An icon character.</param>
    /// <returns>The name, or <see langword="null"/> for a glyph that is not in the catalog.</returns>
    public static string? NameOf(string? glyph) => All.FirstOrDefault(icon => icon.Glyph == glyph)?.Name;

    /// <summary>One section's icons, as the catalog lists them.</summary>
    /// <param name="section">The section they belong to.</param>
    /// <param name="icons">Their glyphs, names and search words, in picker order.</param>
    /// <returns>The icons.</returns>
    private static IEnumerable<GroupIcon> Section(GroupIconSection section, (string Glyph, string Name, string Keywords)[] icons) =>
        icons.Select(icon => new GroupIcon(icon.Glyph, icon.Name, section, icon.Keywords));
}
