# MvcBB Fic Library

A fan fiction library mod for MvcBB, built against MvcBB's mod framework
(`MvcBB.ModKit`). Members write online books made of chapters and pages,
keep them as drafts until they're ready, and publish them for every other
signed-in member to read, like and comment on. Lives in its own solution,
separate from MvcBB's core codebase.

Requires MvcBB.ModKit **1.1.0** or later (core's view slots).

## Architecture

- **MvcBB.FicLibrary.Api** - the API-side half: data access, permission
  rules, word filtering, and the HTTP endpoints MvcBB.App's side calls.
  Implements `IApiMod`, so MvcBB.API discovers it, registers its endpoints,
  and installs its database schema automatically once the built assembly is
  placed in MvcBB.API's `Mods/` folder.
- **MvcBB.FicLibrary.App** - the library pages, reading view, editors and
  view slot components, as a Razor Class Library. Implements `IAppMod`, so
  MvcBB.App discovers it, registers its controller and precompiled views,
  adds its "Fic Library" nav link, and renders its view components into
  core pages once its built assembly is placed in MvcBB.App's `Mods/` folder.
- **MvcBB.FicLibrary.Tests** - xUnit tests for the API's rules (drafts,
  publishing, permissions, likes, comments, search, ordering, word filter)
  against the in-memory provider, plus the App's helpers.

Both mod projects depend only on `MvcBB.ModKit` and `MvcBB.Shared` (plus, for
the API, MvcBB's own connection-factory projects for direct database access)
- never on MvcBB.App's or MvcBB.API's internal types. Core features are
reused through `MvcBB.Shared`:
- **BBCode and smilies**: pages, descriptions and comments are rendered with
  core's `IBBCodeService`, which HTML-encodes everything before applying
  tags, with core's active smilies. The editors use core's own BBCode
  toolbar (`Views/Shared/_BBCodeToolbar.cshtml`).
- **Word filter**: every piece of member-written text (book titles and
  descriptions, chapter titles, pages, comments) goes through core's
  `IWordFilterRepository` and `WordFilterApplier` before it's saved, exactly
  as core filters posts, so the stored text is already clean.

## Functionality

### The library
- The **Fic Library** page (nav link) lists published books, most recently
  updated first, 20 per page, each with its cover, author, a short teaser
  and its chapter, like and comment counts.
- **Search** by title, by author, or both (a single box with a "search in"
  choice). Matching is "contains", ignoring case.
- A **My books** panel lists the member's own books, drafts included, with
  how many of their chapters are published.
- Administrators also see a **Drafts by other authors** panel under it: every
  draft book written by someone else, newest first, 10 per page, with the
  author, chapter count and a link to the book. It uses an Administrator-only
  API endpoint (`GET api/mods/ficlibrary/books/drafts`); everyone else gets 403.
- Clicking an author shows all of that author's published books.

### Books, chapters and pages
- **Write a new book** from the library page: a title, a BBCode description,
  and an optional cover image. A new book is a **draft**: only its author
  and Administrators can see it.
- A book holds **chapters**, each with a title and an optional number (a
  prologue, interlude or appendix doesn't need one). Chapters are read in
  the order the author arranges them (move up and down), not by number.
- A chapter holds **pages**: each is a block of BBCode with smilies, like a
  forum post, of up to 100,000 characters. Long chapters are split over
  several pages, read one page at a time with page and chapter navigation.
  Pages can be reordered too.

### Publishing
- **Publish the book** to make it visible to every signed-in member.
  Administrators can also publish another author's draft book or chapter
  (the Publish buttons show for them). The
  author can publish it together with all its draft chapters (the default),
  or on its own.
- **Publish a chapter** to make that chapter readable. If the book is still a
  draft, publishing a chapter publishes the book too; its other chapters
  stay as they were.
- In a published book, readers see only the published chapters.
- **Back to draft**: the author or an Administrator can move a published
  chapter, or the whole book, back to draft. A book moved back to draft
  keeps each chapter's own state, ready to be published again.

### Likes and comments
- Any signed-in member except the author can **like** a published book (no
  self-promotion), and unlike it again.
- Any signed-in member can **comment** on a published book (BBCode works in
  comments too).

### Who can do what

| | Author | Other members | Administrators |
| --- | --- | --- | --- |
| See a draft book or chapter | Yes | No (404) | Yes |
| Edit, add to, reorder | Yes | No | Yes |
| Publish a book or chapter | Yes | No | Yes (the author stays shown) |
| Move a book or chapter back to draft | Yes | No | Yes |
| Delete a book, chapter or page | Own only | No | Any |
| Like a published book | No | Yes | Yes (not their own) |
| Comment | Yes | Yes | Yes |
| Delete a comment | Own comments | Own comments | Any |

Deleting a book removes its chapters, pages, likes, comments and cover
image. Deleting a chapter removes its pages.

### On core pages (view slots)
- **Home page** (`home.right`): a "Fic Library" card with the five latest
  published books.
- **Profiles** (`profile.sidebar`): "N books in the Fic Library" under the
  avatar, linking to that member's published books, when they have any.
- **Stylesheet** (`layout.head`): the mod's `ficlibrary.css`, embedded in the
  DLL and served by MvcBB.App at `/_mods/ficlibrary/css/ficlibrary.css`.

None of these render for guests.

## Data providers

Supports all three of MvcBB's data providers - SQL Server, PostgreSQL, and
the in-memory provider used for local development - following whichever
`DataProvider` MvcBB.API itself is configured with. Schema for SQL Server and
PostgreSQL is created automatically (idempotently, safe to redeploy) the first
time the mod runs against a database that doesn't have it yet, and upgraded
whenever the mod's `Version` changes.

| SQL Server | PostgreSQL | Holds |
| --- | --- | --- |
| `dbo.Mod_FicLibrary_Books` | `public.mod_ficlibrary_books` | Id, AuthorUserId, Title, Description, ImageFileName (unique), IsPublished, PublishedAt (first publication), CreatedAt, UpdatedAt |
| `dbo.Mod_FicLibrary_Chapters` | `public.mod_ficlibrary_chapters` | Id, BookId, Title, ChapterNumber (optional), Position, IsPublished, PublishedAt, CreatedAt, UpdatedAt |
| `dbo.Mod_FicLibrary_Pages` | `public.mod_ficlibrary_pages` | Id, ChapterId, Position, Content (`NVARCHAR(MAX)` / `TEXT`), CreatedAt, UpdatedAt |
| `dbo.Mod_FicLibrary_Likes` | `public.mod_ficlibrary_likes` | BookId, UserId (together the primary key, so one like per member), CreatedAt |
| `dbo.Mod_FicLibrary_Comments` | `public.mod_ficlibrary_comments` | Id, BookId, UserId, Content, CreatedAt |

Chapters, pages, likes and comments cascade from their book (and pages from
their chapter), so a delete is one statement. Author and commenter columns
reference core's `Users` table without a cascade: core anonymizes accounts
rather than deleting them, so a member's books and comments stay in place.
Chapter, like and comment counts are computed on read rather than stored.

"Most recently updated" means the last change readers could see: publishing
the book or a chapter, or editing the book or a published chapter or page.
Work on drafts doesn't move a book up the library.

## Security

- **Login everywhere.** Every App page, every cover image, and every API
  endpoint requires a signed-in member. The App calls the API with the
  member's own token, never a shared or service token.
- **Rules enforced by the API.** Every permission in the table above is
  checked in the API (`FicLibraryAccess`), not just by hiding buttons. A
  draft the member can't see answers 404, the same as one that doesn't
  exist, so drafts can't be found by trying ids.
- **Uploads.** Cover images are checked by their actual bytes (PNG, JPEG,
  GIF or WebP signature), not just the name and content type, limited to
  5 MB, and saved under a random file name with the extension of what they
  really are. If the API rejects the change, the saved file is deleted
  again. Each member can upload up to 20 images per 10 minutes.
- **One book per file.** The API only accepts image names in the exact shape
  the App generates and refuses one another book already uses (backed by a
  unique index). Image deletion never leaves the image folder.
- **Private files.** Images are stored outside `wwwroot` and served by the
  mod's controller at `/images/ficlibrary/<file>` with the right content
  type, `X-Content-Type-Options: nosniff` and private caching.
- **CSRF and XSS.** Every form post carries an antiforgery token. BBCode goes
  through core's encoding renderer; everything else is encoded by Razor.
- **Rate limits.** Comments (30 per 10 minutes per member) and image uploads
  are counted in memory, so they reset when MvcBB.App restarts.

## Configuration

Optional, in MvcBB.App's configuration:

| Setting | Default | Meaning |
| --- | --- | --- |
| `FicLibrary:StoragePath` | `App_Data/ficlibrary` under MvcBB.App's content root | Where cover images are kept. Relative paths are resolved from the content root. Must not be inside `wwwroot`, and MvcBB.App's process needs write access. |

## Installing

1. Build the solution (`dotnet build MvcBB.FicLibrary.slnx`), and optionally
   run the tests (`dotnet test MvcBB.FicLibrary.slnx`).
2. Copy `MvcBB.FicLibrary.Api.dll` into MvcBB.API's own `Mods/` folder (next
   to its other build output), and `MvcBB.FicLibrary.App.dll` into
   MvcBB.App's `Mods/` folder.
3. Restart both processes, so each discovers the new mod and (for the API)
   installs its schema.
4. Sign in as an Administrator, open the Mods page, and enable "Fic Library".
   It can be disabled again the same way at any time, with no restart
   required either way. While disabled, its pages, images, stylesheet and
   slot output all disappear (within about 10 seconds); its data is kept.

If a web server or CDN in front of MvcBB.App serves `/images/` directly from
disk, exclude `/images/ficlibrary/` so requests reach MvcBB.App.

## Upgrading to 1.0.1

1.0.1 is a bug-fix release. Replace both DLLs and restart both processes.

- Success and error messages on the library, book, chapter and page editor
  pages showed twice, because the pages repeated the messages core's layout
  already shows at the top of every page. They now show once.
- MvcBB.API re-runs the mod's install step because the version changed. It
  makes no schema changes in this release.

## Upgrading to 1.1.0

Replace both DLLs and restart both processes (the API and the App must be
upgraded together, since the library page now calls a new endpoint).

- Administrators now see a "Drafts by other authors" card under "My books" on
  the Fic Library page, listing other members' draft books (author, chapter
  count, link). It is paged, newest first.
- New Administrator-only API endpoint `GET /api/mods/ficlibrary/books/drafts`.
  No schema changes.
- Administrators have every control an author has over any book: edit, add and
  reorder chapters and pages, publish, back to draft and delete (previously
  only the author could edit or publish). The author remains the one shown; no
  notifications exist in the mod, so the author isn't told.

## Upgrading to 1.1.1

Replace both DLLs and restart both processes. No schema or API changes; MvcBB.API re-runs the mod's install step because the version changed.

- Optional: connect to the API over loopback. When MvcBB.App and MvcBB.API run on
  the same server and the App reaches the API through its public address (for
  example behind a CDN proxy), set `Api:UseLoopback` to `true` in MvcBB.App's
  configuration (default `false`, so nothing changes unless you turn it on) to
  open the connection to this machine instead; `Api:LoopbackAddress` (default
  `127.0.0.1`) can name a different local IP. The URL, Host header and
  certificate validation are unchanged, and a failed local connect falls back to
  a normal one. These are the forum's own settings, so one setting covers every
  mod that uses them. See "Connecting to the API over loopback" in the MvcBB
  README for the IIS binding requirements and how to verify; log category
  `MvcBB.FicLibrary.ApiLoopback`. It needs MvcBB 1.6.3 or later (its declared `MinAppVersion`,
  which includes the `LoopbackConnector` helper in `MvcBB.Shared`), and the App
  DLL rebuilt against it. The API DLL is unchanged apart from its version.
