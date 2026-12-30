# Scanline Studio HTML help

In the application, open **Help → User guide**. During development, `index.html` can also be opened
directly in a browser. The guide is deliberately static and dependency-free, so search, navigation,
responsive layout, and printing work without a web server or internet access.

## Updating the guide

Most application changes require editing only `index.html`:

1. Find the matching `<article data-help-topic>` and update its ordinary HTML content.
2. Keep the article's `id` stable so old bookmarks continue to work.
3. Update `data-keywords` with synonyms that do not naturally appear in the visible text.
4. For a new topic, copy an existing article and set:
   - a unique, URL-safe `id`;
   - `data-help-topic`;
   - a `data-category` matching an existing category or naming a new one;
   - a concise `data-keywords` list;
   - one `h2`, which becomes the contents and search-result title.
5. Update the `help-version` meta value when the guide is released. The visible revision is filled from it automatically.

`help.js` builds the contents and search index from the articles at runtime. There is no generated
search-index file or hand-maintained contents list. Article order in `index.html` is the navigation
order; the first appearance of a category sets category order.

Screenshots are intentionally avoided. They become stale quickly, are hard to localize, and often
hide the control names users need to search. Add one only when a spatial relationship cannot be
explained clearly in text, and keep it in an `images/` subdirectory with useful alternative text.

## Adding a translated guide

`MainViewModel.UserGuidePath` (`HelpGuidePathResolver`) opens `help/<languageCode>/index.html` for
the active interface language, falling back to English (`help/index.html`) when no translation
exists yet — `<languageCode>` is `CultureInfo.TwoLetterISOLanguageName`, the same code
`JsonLocalizationService` uses for `assets/locale/<languageCode>.json`. To add a translation:

1. Copy `index.html` to a new `assets/help/<languageCode>/index.html`, and translate its visible
   text — article bodies, the glossary, and the two `window.ScanlineHelpStrings` values (the
   runtime "no results" and "unversioned" chrome strings `help.js` reads).
2. Keep the same set of `<article>` `id`s as the English original — `check-help.mjs` fails the
   build if a translated guide is missing a topic the English guide has, or has one the English
   guide doesn't.
3. Point `<link>`/`<script>` tags at the shared `../styles.css`, `../help-search.js`, `../help.js`
   one directory up — these three files stay untranslated and single-sourced.
4. Run the structural check (below) before shipping the translation.

The Host project's build already copies any `assets/help/<languageCode>/index.html` alongside the
English guide — no `.csproj` change is needed to add a language.

## Explaining hard terms

Write for a technically comfortable but non-expert reader — plain wording first, before reaching
for a hover explanation. When a term genuinely needs defining, add it once to the `glossary`
article's `<dl>` with a stable `id="glossary-<term>"` on its `<dt>`, then link the term's first bare
occurrence per article with `<a class="term" href="#glossary-<term>">...</a>`. The tooltip (built in
`help.js`) reads the definition live from that `<dt>`/`<dd>` pair at hover/focus time — there is no
second copy to keep in sync, and the link itself is a working fallback with no JavaScript or on a
touch device with no hover. Don't link every occurrence of a term in the same article; the first is
enough.

## Update checklist

- **Any change that adds, renames, or removes a user-visible Options field, menu item, dialog, or
  workflow step must update this guide in the same change**, and pass the structural check below,
  before the change is considered done — a stale guide is a real regression, not a follow-up.
- Compare main menu items and tab names with `src/ScanlineStudio.UI/Views/MainWindow.axaml`.
- Compare Options sections with `src/ScanlineStudio.UI/Views/OptionsWindowView.axaml`.
- Compare visible wording with `assets/locale/en.json`.
- Describe shipped behavior only; do not document roadmap-only controls as available.
- Search the guide for renamed or removed UI labels.
- Open `index.html` through a `file://` URL and test search, keyboard navigation, mobile width, and print preview.
- Run the structural check documented below.

## Structural check

From the repository root:

```sh
node assets/help/check-help.mjs
```

The check validates topic IDs, internal fragment links, required metadata, local assets, and a small
set of search expectations. It also runs the full structural check against every
`assets/help/<languageCode>/index.html` it finds, and fails if a translated guide's topic-ID set
doesn't exactly match the English one. It uses only Node.js built-ins and does not download packages.

## Files

- `index.html` — semantic help content and release metadata.
- `styles.css` — visual design, responsive layout, and print rules.
- `help-search.js` — pure offline search and ranking shared by the browser and structural check.
- `help.js` — generated contents, search UI, keyboard behavior, active-topic tracking, and the hover/focus term-tooltip mechanism.
- `check-help.mjs` — dependency-free structural regression check.

## Keep translations aligned

Use the culture tag in `assets/locale/locales.json` for the language picker. For a regional or
script-specific culture such as `pt-BR` or `zh-Hans`, use the two-letter language for file lookup.
For example, the Brazilian Portuguese files belong in `assets/locale/pt.json`, `assets/help/pt/`
and `assets/feedback/pt/`. Only one variant per two-letter language can be active in a build.

Keep all UI keys, .NET format items, macro tokens, keyboard shortcuts, HTML IDs and link targets.
Translate the visible text and search labels. Preserve file extensions, commands, sample calls,
tone pairs, numbers, checksums and test vectors. Keep the distinction between ordinary live FSK-ID
and the experimental WAV format explicit. Use the same wording for important actions in the guide
and on screen, especially Stop TX, approval, logging and deletion.

Check the two feedback templates as well as Help. Keep form field names, values, runtime variables
and script placeholders intact. Test the form without submitting it. Keep the website's English help
body and shared search script in sync with the packaged originals. Preserve the website's canonical
URL and icons. Test search in the language's own script and check large text at 1280 × 720.

Run `node assets/check-locales.mjs` to check the shipped language files, format items,
form fields and runtime placeholders. Run `node assets/help/check-help.mjs` to check guide
structure, links, search and key control names. Match the header labels to RadioStatus and the
Radio / CAT labels to Options.Radio. These can differ in the same language. Keep the Pwr
explanation and both mode labels together in the workspace list. The host packaging tests verify the five FSK vectors in every
shipped guide. The UI font tests exercise the operator workflow at both text sizes.

Translations added for French, Brazilian Portuguese, Japanese, Simplified Chinese, Russian,
Italian, Polish, Spanish and Indonesian are machine-assisted drafts with targeted terminology
and layout review. Before a release, ask operators fluent in each language to check the guide,
technical settings and radio controls. Keep the English protocol reference available when
implementing or testing the experimental packet format.
