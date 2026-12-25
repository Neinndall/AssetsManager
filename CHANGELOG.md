AssetsManager - League of Legends | v4.2.0.15

Bug Fixes
  - Asset Explorer / Dual View keeps your panel widths when you switch tabs.
  - Asset Explorer / Switching to a pinned tab selects its file in the tree and keeps the temporary tab intact.
  - Find in Document / Ctrl+F keeps your search and refreshes matches when you switch or edit documents, preventing crashes with Previous or Next.
  - 3D Studio / Transparent UHD snapshots keep a transparent background instead of saving the checkerboard pattern.
  - 3D Studio / Exiting Studio or switching views releases graphics memory properly, including active visual effects and map depth buffers.
  - 3D Studio / Switching between characters in a multi-character scene keeps attached visual effects running smoothly without resetting them.
  - 3D Studio / Character outlines rendered with game shaders now follow the active form and game state conditions, including mirrored models.
  - 3D Studio / Switching to a character form that reloads the model now updates idle effects and active state indicators reliably.
  - 3D Studio / Custom map sun, fog, post-processing and ambient occlusion overrides reset when switching to another map or closing the project.
  - 3D Studio / Rapidly switching skins, clips or maps no longer triggers cancellation errors or wastes work loading superseded character models.
  - 3D Studio / Looping character animations keep idle and persistent visual effects running smoothly instead of resetting them on every loop.
  - 3D Studio / Repeating trail effects with per-particle UV scrolling no longer show backwards texture seams across segments.
  - 3D Studio / Viewport rendering now syncs with display refresh frames instead of a low-resolution timer, fixing jagged short-lived trail effects and improving frame pacing.
  - 3D Studio / Mouse-wheel zoom in Orbit mode keeps the camera pivot centered on the subject without drifting through the model, and pauses camera updates while hidden.
  - 3D Studio / Timeline scrubbing while paused, motion preset changes, and loop range handles now update smoothly without duplicate seeks, clipped needles or out-of-sync rig loops.
  - 3D Studio / Project file browser releases preview and thumbnail bitmaps cleanly and avoids cancellation errors during rapid folder or selection changes.
  - Comparison Results / Retry Failed now keeps each item's original RAW or Smart export mode, Shift+Click selects card ranges in Results, search typing is debounced, and closing the window while thumbnails load no longer triggers disposal errors.
  - Comparison Results / Removed asset cards in Results now show their previous file size instead of N/A.
  - Commit History / Commit cards and right-side action buttons now share a uniform width and alignment across all rows.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.14

HOTFIX UPDATE
Asset Explorer now lets you search inside files across the loaded tree or within a single folder or WAD. You can track progress, see how many files match and cancel with Esc. Nexus Finisher icons and splash images now show searchable names and descriptions. Local opens AssetsExtracted from both Home and Explorer, and Open Custom Folder lets you browse other directories. This hotfix also corrects breadcrumb alignment and removes duplicate warnings for missing folders.

New Features
  - Asset Explorer / Nexus Finisher icons and splash images now show their official name and description and support *metadata searches.
  - Asset Explorer / Search in Files finds literal text in supported files and filters the tree to matching paths.
  - Asset Explorer / Open Custom Folder lets you browse any local folder from the toolbar.

Improvements
  - Asset Explorer / Select a folder or WAD and click "Limit to" below the search box to narrow your search.
  - Asset Explorer / Track search progress and matching files in the tree panel, or press Esc to cancel.
  - Local Files / The file tree names the missing folder and shows how to choose another one.

Bug Fixes
  - Asset Explorer / Breadcrumbs align with the folder icon and show the root folder name for local paths.
  - Asset Explorer / Local now opens AssetsExtracted just like Local Files on Home.
  - Asset Explorer / Opening PBE, LIVE or Local with a missing folder no longer logs the same warning twice.
  - Local Files / Opening Local Files no longer displays application files when AssetsExtracted is missing.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.13

HOTFIX UPDATE
This hotfix introduces independent export preferences for Asset Explorer and Comparator, including SVG conversion and standalone WEM support. Settings now feature clearer sections and descriptions. API Center improves client connectivity, Hextech Chest searches and artwork accuracy. This update also fixes manifest sorting across regional date formats, restores version range selection, improves Asset Watcher reliability and reduces memory usage during SVG previews and texture exports.

New Features
  - Settings / Explorer and Comparison Results share Smart Export preferences, separate from Comparator's Auto-extract new assets settings.
  - Smart Export / Keep TEX and DDS textures or convert them to PNG or JPEG. Keep supported game data or convert it to JSON.
  - SVG / Keep vector files or export transparent PNGs up to 4096 px on the longest side in Smart Export and Auto-extract.
  - Comparator / Auto-extract can convert standalone WEM files to OGG, WAV, MP3 or FLAC while keeping BNK and WPK banks intact.

Improvements
  - Settings / All 14 sections in General, Default Paths and Advanced now have matching headers with icons and descriptions.
  - Asset Explorer / Choose Original for audio to keep sound banks intact and count each bank once in export progress.
  - Asset Explorer / Smart Export frees memory after each texture conversion.
  - Comparison Results / Files kept in their source format now show Original even when exported with Smart.
  - API Center / Search Hextech Chest rewards faster.
  - API Center / All tabs follow the selected LIVE or PBE client after a restart without saving its local password.
  - Asset Explorer / SVG previews release memory when replaced or closed.

Changes
  - API Center / Local LIVE and PBE connections no longer require a bundled Riot certificate.
  - Asset Explorer / The Favorites panel is now hidden by default.
  - Smart Export / Audio, video, textures, SVG and data now default to Original. Existing format choices are preserved.

Bug Fixes
  - Settings / Reset Defaults now clears the TFT PBE directory along with the League PBE and Live directories.
  - Versions / Manifests now appear newest first in all three tabs regardless of regional date format.
  - Versions / Shift selects a range on the current page and Ctrl+Shift adds a range in League Client, Game Client and TFT PBE.
  - Asset Watcher / The first background check now saves the file state so changes can be detected after a restart.
  - Dashboard / PBE maintenance and global alerts now use the same warning color.
  - API Center / Mythic Shop and Sales Catalog now show the correct artwork when different chromas share an image filename.
  - API Center / Hextech rewards now show missing icons such as the Hextech Key, including in saved results.
  - Image Comparison / Large SVG exports show the reduced resolution before saving to prevent excessive memory use.
  - API Center / Closing the panel while it loads no longer restarts client polling.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.12

HOTFIX UPDATE
This hotfix adds Hextech Chests to API Center. Browse drop odds, filter possible rewards, and revisit saved results offline. Authenticate from the action bar and see your region alongside the token status. In Asset Explorer, favorites open their files and folders directly again, and SVG previews and comparisons stay sharp when enlarged.

New Features
  - API Center / Browse Hextech Chest drop odds and rewards with local artwork and offline snapshots.

Improvements
  - API Center / Authenticate from the action bar and see your region alongside the token status.

Changes
  - Asset Explorer / Favorites are direct links to their files and folders again. Right-click actions are available from the tree and gallery.
  - API Center / Fetch Chest keeps its label and is disabled while loading, like the other fetch buttons.

Bug Fixes
  - Restored SVG previews, thumbnails, and visual comparisons with sharp rendering when enlarged.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.11

HOTFIX UPDATE
This hotfix restores 3D Studio’s game shaders for champions, maps, and visual effects after League of Legends patch 17.1. The viewport stays responsive when changing map VFX quality, and animated champion materials stay in sync during loops and timeline scrubbing. GAME Hash Guessing builds texture candidates faster and finds more skin textures, numbered animation takes, shaders, and esports banners. In Asset Explorer, favorites appear alongside the tree with matching icons and share the same right-click actions as the tree and gallery. Image Merger enables Export when the latest preview finishes. Unavailable actions stay visible and dimmed during operations, and the preferred game locale uses a blue chip with a yellow star.

Improvements
  - GAME Hash Guessing / Texture Build-list reuses encoded prefixes and filters hash lookups on a single thread while preserving search limits and match order.
  - GAME Hash Guessing / BIN-referenced animations now cover numbered takes even when the parent clip is missing.
  - GAME Hash Guessing / Texture Build-list combines skin texture names with numbered sampler roles and checks them against links in the owning material BIN.
  - GAME Hash Guessing / Basic Suite and Banner Guess reuse texture names to find family-prefixed shaders and dated esports banners. Banner Guess also checks four-letter sponsor codes in recurring yearly patterns.
  - 3D Studio / Kept viewport rendering responsive during continuous mouse movement and eliminated stalls and animation resets when changing map VFX quality.
  - 3D Studio / Kept animated champion shaders flowing seamlessly across looping animations while staying synced when scrubbing the timeline.
  - Manage Versions / Matched the preferred locale chip to the standard blue style while keeping the yellow star icon.
  - Interface / Disabled actions in Backups, Asset Tracker and API Center stay visible and dimmed while work is in progress.
  - Asset Explorer / Favorites, tree rows, and gallery items share the same right-click actions, including export and Add to Image Merger.
  - Asset Explorer / Favorites and the tree appear together after loading, with matching file and folder icons.

Bug Fixes
  - 3D Studio / Restored game shaders for champions, maps and visual effects following League of Legends patch 17.1.
  - Image Merger / Export becomes available when the latest preview finishes after rapid layout changes.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.10

HOTFIX UPDATE
This hotfix expands GAME Hash Guessing coverage and performance while refining Manage Versions locale controls and the code/diff viewing experience. GAME now finds map navigation textures, game mode logos, item and anvil icons in new AutoAtlas folders, textures reused in remade skins, and seasonal esports banners with numbered or singular sponsor names. Scans run faster and identify the WAD that references each linked icon. In Manage Versions, your preferred game locale is now visually separated and protected from Clear, while Only Preferred toggles between your preferred locale and all saved manual locales without deleting them. In addition, links in code, diff, and notepad views now use a readable dark-theme style with Ctrl+Click navigation, and pressing Ctrl+F in Explorer document preview automatically focuses the search box.

Improvements
  - Hash Guessing / GAME now finds map navigation textures through SubstituteExtensions and Grep WAD.
  - Hash Guessing / GAME scans fewer unrelated files and checks shader and extension variants faster.
  - Hash Guessing / GAME Grep WAD finds item and anvil icons in new AutoAtlas folders by learning naming and size patterns from related folders.
  - Hash Guessing / GAME Grep WAD finds textures reused in remade skins.
  - Hash Guessing / GAME Banner Guess finds numbered sponsor names and singular variants on seasonal banners.
  - Hash Guessing / GAME Grep WAD finds game mode logos in previously unknown folders, including 13 Map12 logos verified on the PBE.
  - Code & Diff Viewers / Links in code, diff, and notepad views now use a readable light-blue style without underline and open with Ctrl+Click.
  - Manage Versions / Preferred game locale is now separated and protected from Clear, and Only Preferred toggles between preferred-only and all saved manual locales without deleting them.

Bug Fixes
  - Hash Guessing / GAME Grep WAD now credits the WAD that references an AutoAtlas icon instead of the first map scanned.
  - Explorer / Pressing Ctrl+F in document preview now focuses the in-document search box automatically.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.9

HOTFIX UPDATE
This hotfix significantly expands LCU Hash Guessing discovery and improves locale selection in Manage Versions. In Hash Guessing Lab, LCU Custom adds `GuessDuplicateAssets` to locate identical client files across learned and dynamic plugin folders by WAD checksum, along with `GuessPluginAssetAliases` for shared role icons, position icons, promotion media, modal artwork, and hyphen/underscore filename variants. LCU Grep WAD now expands dynamic JavaScript asset templates, Shoppefront store assets, and Lottie animations with their linked images, while LCU V1 and word insertion run faster by skipping unrelated plugins and reusing remaining attempts. Finally, Manage Versions adds `Only Preferred` and `Clear` quick actions to the Download Locales menu and automatically selects your Preferred Game Locale when changed in Settings.

New Features
  - Hash Guessing / Select `GuessDuplicateAssets` in LCU Custom to find duplicate client assets by WAD checksum across learned and dynamic plugin folders.
  - Hash Guessing / Select `GuessPluginAssetAliases` in LCU Custom to find shared role icons, position icons, promotion videos, sounds and modal artwork in alternate folders.

Improvements
  - Hash Guessing / LCU Grep WAD now expands dynamic JavaScript asset templates and Shoppefront store assets.
  - Hash Guessing / LCU Grep WAD now finds Lottie animations and their linked images using embedded names.
  - Hash Guessing / LCU Custom now finds Clash position selector videos shared with Parties.
  - Hash Guessing / LCU Custom also checks filenames with hyphens or underscores while keeping folder names intact.
  - Hash Guessing / LCU now finds Jade rank crests, Sanctum videos, GAME textures and localized catalogs referenced by client scripts.
  - Hash Guessing / LCU V1 checks single names first and skips the full search when only other plugins remain.
  - Hash Guessing / LCU word insertion reuses attempts from unrelated plugins to check more filenames.
  - Manage Versions / Added `Only Preferred` and `Clear` quick actions in the Download Locales menu, and automatically select the chosen Preferred Game Locale when changing it in Settings.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.8

HOTFIX UPDATE
This hotfix refines the Diff Viewer, Monitor Suite, and overall window presentation on Windows. In Diff Viewer, scrolling through large text and JSON comparisons is now smoother, opening or navigating a diff automatically jumps to the first difference with a visible caret, and editors no longer scroll past the end of the file. In Monitor Suite, Sales skins resolve splash art reliably even when store names include extra spaces or differ from the game catalog, Asset Tracker cards feature a cleaner centered title with a matching trash remove button, and scheduled PBE maintenances no longer send duplicate alerts when crossing their start time. Finally, this update removes the inline cancel button from the bottom Status Bar, restores the multi-selection `View Selected Differences` context menu label in WAD Comparator, and eliminates the brief white flash when opening or re-showing dark windows and dialogs on Windows.

Improvements
  - Diff Viewer / Improved scrolling smoothness and responsiveness on very large text and JSON comparisons.
  - Asset Tracker / Simplified asset cards with a centered title, removed the duplicate ID subtitle, and matched the remove button style with a trash icon.
  - Status Bar / Removed the inline cancel `X` button and aligned the progress percentage cleanly to the right edge.

Bug Fixes
  - Diff Viewer / Restored automatic jump to the first difference and visible text caret focus when opening or navigating a text or JSON comparison, and prevented scrolling past the end of the document into empty space.
  - WAD Comparator / Restored dynamic `View Selected Differences` context menu label when multiple comparison items are selected.
  - API Center / Fixed missing splash art on Sales skins whose store name includes extra spaces or differs from the game catalog.
  - Dialogs / Eliminated the brief white flash when opening or re-showing dark windows and progress dialogs on Windows.
  - Monitor / Prevented duplicate PBE maintenance notifications when a scheduled maintenance reaches its start time.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.7

HOTFIX UPDATE
This hotfix polishes the Output Console, API Center, Image Comparison, and Asset Explorer. In API Center, you can now pick active, upcoming, or past Event Passes directly from `event-hub.json` next to Manual Pass ID, exported Sales PNG cards render their clock and placeholder icons cleanly, and non-RP Essence Emporium skins are filtered out of Sales. In Image Comparison, MP4 and GIF timeline exports now complete reliably, include optional OLD / NEW corner badges, and log clickable output links in the Output Console. Finally, this update fixes Output Console auto-scroll and splitter resizing from a collapsed state, restores fit-to-viewport image previews and clean search-match highlighting in Asset Explorer, and adjusts installation dropdown widths in WAD Comparator and Manage Versions.

Improvements
  - API Center / Added a quick picker next to Manual Pass ID to select active, upcoming, or past passes directly from `event-hub.json`.
  - Image Comparison / Added optional OLD / NEW corner badges to exported MP4 and GIF timeline animations (enabled by default in Export Settings), and logged clickable export links in the Output Console.

Bug Fixes
  - Output Console / Fixed the latest log entry being clipped below the viewport so newly added messages always scroll fully into view.
  - Output Console / Dragging the resize handle up from a collapsed console now reveals logs immediately and remembers the resized height.
  - API Center / Rendered the clock and placeholder icons in exported PNG cards so the countdown badge no longer shows a blank gap.
  - API Center / Filtered out non-RP Essence Emporium skins (0 RP / 0% discount) from the Sales catalog.
  - Image Comparison / Fixed MP4 and GIF timeline animation export failing silently due to reading UI controls from a background thread.
  - Asset Explorer / Fitted image previews to the available viewport without overflowing into horizontal or vertical scrollbars.
  - Asset Explorer / Removed extra spacing inserted around highlighted search matches in tree item names.
  - WAD Comparator & Manage Versions / Adjusted installation and quick-pick dropdown widths to fit installation names cleanly without unnecessary truncation.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.6

HOTFIX UPDATE
This hotfix adds standalone Teamfight Tactics PBE support to Manage Versions and polishes everyday navigation in Asset Explorer. You can now configure a dedicated "TFT PBE Directory" in Settings > Default Paths, fetch the latest TFT PBE manifests alongside League of Legends, and patch your TFT PBE installation directly from the new "TFT PBE" tab. In Asset Explorer, image previews now stay visible while the next image loads to eliminate visual flicker, and the filter box once again remembers your last five searches so you can quickly reuse or remove them.

New Features
  - Manage Versions & Settings / Added TFT PBE manifest fetching and patching with a dedicated `TFT PBE` tab and configurable `TFT PBE Directory` in Default Paths.

Improvements
  - Asset Explorer / The current image stays visible until the next preview is ready.

Bug Fixes
  - Asset Explorer / Restored the last five searches in the filter box so you can reuse or remove them.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.5

HOTFIX UPDATE
This hotfix focuses on streamlining language management, strengthening the "Hash Guessing Lab," and refining the visual and audio presentation on Windows 11. You can now set a "preferred game locale," ensuring that "Manage Versions" loads only your chosen language upon startup. This is complemented by an "+ Add" selector with a built-in search function, automatic detection of Riot manifests, and persistent user preferences. Additionally, "Banner Guess" now features dynamic year derivation, learned league prefixes, and new templates. The progress dialog has been updated to separate its title from the rest of the content and now includes a live match counter ("found"), alongside improved synchronization and pre-validation checks. The gray border around flyouts in the "Obsidian" theme has been removed, and notification sounds are now played via WASAPI to match the native audio quality of Windows 11.

New Features
  - Manage Versions & Settings / Added a `Preferred game locale` setting so Manage Versions starts with only your chosen language, plus a searchable `+ Add` selector with automatic Riot manifest locale discovery and persistent preferences.

Improvements
  - Hash Guessing Lab / Expanded `Banner Guess` with automatic dynamic year derivation, learned league prefixes, and year-in-middle/variant templates (`{league}_{year}_{sponsor}`, `_alt`).
  - Hash Guessing Lab / Separated the progress dialog window title (`Hash Guessing Lab`) from the active operation header and added a live `found` match badge.
  - Hash Guessing Lab / Restored final resolved-count sync, GrepWad initial status messages, and pre-validation warnings on missing inventory or directories.

Bug Fixes
  - UI / Removed Avalonia's default gray outer frame around popup flyouts so all flyout panels render cleanly with the Obsidian theme.
  - Notifications / Played the tray toast chime through Windows Media Foundation (WASAPI) so notification audio matches native Windows 11 quality instead of legacy WinMM output.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.4

HOTFIX UPDATE
This hotfix introduces a redesigned Hextech-inspired app logo, replaces legacy tray balloons with a Luxury Obsidian desktop toast notification with Windows chime and click-to-restore support, overhauls API Center with artwork cards, offline cache controls, full-grid PNG exports, content-ID icon resolution, and an LCU auth crash fix, restores full Diff Viewer parity (unsupported-format guard, parsed `.bnk` audio-event diffs, batch diffs, and filtered minimap sync), polishes WAD Comparator trees (plugin folder names, duplicate filename disambiguation, WAD/category context menus, Quick Pick, and backup badges), fixes Output Console auto-scroll and link spacing, restores default picker folders, and renames the output folder to `AssetsExtracted/`.

Improvements
  - Branding / Redesigned the application logo (`logo.png` / `logo.ico`) with a slim brushed-gold ring, Shadow Isles mist, engraved gold L, and Hextech wrench with cyan crystal core.
  - API Center / Added an offline-cache-disabled notice with a one-click Load Cached action and cleared cache-loaded tabs immediately when turning Offline Cache Persistence off.
  - API Center / Redesigned Sales Catalog, Mythic Shop, and Event Passes with artwork cards, pricing/tier badges, in-place reward editing, and full-grid PNG exports.
  - Explorer / Automatically reloaded the open PBE or LIVE tree when Preferred Directory or the active installation path changes in Settings.
  - Comparator / Disambiguated duplicate filenames within the same diff group by showing their parent folder (e.g. `tr_tr/trans.json`, `default/trans.json`).

Changes
  - Extraction / Renamed the default output folder from `AssetsDownloaded/` to `AssetsExtracted/`.

Bug Fixes
  - Notifications / Replaced legacy tray balloons with a Luxury Obsidian desktop toast notification featuring the app logo, Windows notification sound, hover pause, and click-to-restore support.
  - API Center / Fixed clipped top rounded borders and tier accent curves on Sales, Mythic Shop, and Event Pass cards and resolved Mythic Shop items with internal slug names via content ID lookup.
  - API Center / Fixed a null reference crash when authenticating after opening API Center before the League client was running.
  - API Center / Restored automatic offline cache loading, background skin/reward image extraction, Event Pass reward loading, and cached pass selection.
  - Monitor / Restored the category prefix separator (`Comparison |`, `Watcher |`, `WadFile |`), delete divider, and Watcher rename/version metadata in History cards.
  - Comparator / Preserved plugin folder names (e.g. `rcp-*\assets.wad`) in Comparison Results, History, and Explorer trees when comparing the `Plugins` directory directly or in single WAD File mode.
  - Comparator / Restored the right-click context menu on WAD package and diff-category (`New`/`Modified`/`Removed`/`Renamed`) nodes in Comparison Results.
  - Comparator / Fixed nested subfolders and WAD files inside `_old_` backups being tagged as `MAIN` instead of `BACKUP` in metadata badges.
  - Diff Viewer / Blocked unsupported file types (such as `.webm`, `.rec`, `.wem`, `.anm`, `.skl`) from opening in the text diff viewer and restored the unsupported-format notice.
  - Diff Viewer / Restored parsed `.bnk` audio-event diffs, batch diff comparison for multi-selected files, identical-file notices, and semantic `.bin` fallback to full Ritobin.
  - Diff Viewer / Updated the right-hand diff minimap to reflect filtered lines when toggling Only Changed Lines, change-type filters, or Inline mode.
  - Comparator / Fixed the Quick Pick folder icon overlapping the placeholder text when no backup is selected in WAD File mode.
  - UI / Restored default starting directories (`SuggestedStartLocation`) for file and folder pickers across WAD Comparator, API Center, and 3D Studio.
  - Output Console / Fixed auto-scroll stopping one line above the latest log entry.
  - Output Console / Preserved the space immediately before clickable folder links in export logs.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.3

HOTFIX UPDATE
This hotfix restores 3D Studio ground textures, animation clip and spell playback, and timeline readout stability, brings back native Windows desktop notifications and taskbar restore when minimized to the system tray, fixes Settings Browse pickers and scrollbar track clicking, defaults Explorer comparison results to Folder Tree view with folder-structure-aware exports, and expands Hash Guessing Lab coverage and table polish.

Improvements
  - Explorer / Respected the Folder Tree / Flat List view mode when exporting comparison results and the Settings folder-structure toggle when exporting from PBE, LIVE, or Local sources.
  - Explorer / Removed repetitive status badges from the comparison tree, keeping status folders and color-coded names.
  - Explorer / Defaulted comparison backup results to Folder Tree view with a clearer dynamic toggle button to switch between Folder Tree and Flat List.
  - Hash Guessing Lab / Compacted the results table (11px monospace, tighter columns, removed redundant Domain column), enabled column reordering and full-path tooltips, and added a bottom selection bar with quick Copy Path and Copy Hash actions.
  - Hash Guessing Lab / Removed the redundant GREP completion log from the Output Console.
  - Hash Guessing Lab / Expanded GAME GrepWad with AutoAtlas item icon stem normalization, TFT damage-skin loadout BIN family probing (including Chibi themes), iridescent/bloom material gradient variants, direct root SkinMesh textures, parent-skin stem projection, and Pet theme/part texture templates.

Bug Fixes
  - Notifications / Restored native Windows desktop notifications when minimized to the system tray for PBE status, Asset Tracker, Asset Watcher, Riot News, and update alerts.
  - System Tray / Fixed clicking the pinned taskbar icon not restoring the window when minimized to the system tray.
  - Output Console / Fixed extra spacing around clickable file links and removed redundant quotes in Explorer export logs.
  - UI / Fixed clicking the empty scrollbar track not scrolling and widened the clickable area of slim scrollbars.
  - Settings / Fixed Browse buttons in Default Paths not updating the text fields after selecting a folder.
  - 3D Studio / Prevented the timeline time readout from disappearing when toggling Play and Pause.
  - 3D Studio / Fixed animation clips, spells, and bind pose failing to play when selected.
  - 3D Studio / Restored the bundled ground texture in the viewport instead of rendering a solid dark plane.
  - Hash Guessing Lab / Fixed a race condition where late progress callbacks could overwrite the completed status and leave the indeterminate progress bar animating after a strategy finished.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.2

HOTFIX UPDATE
This hotfix improves WAD Comparator, Explorer, Comparison Results, and Output Console polish—introducing a Monitor-style Start Comparison action card, unified 2px splitters, smart WAD naming (concise Game filenames and full Plugins\ paths without merging), and native Hierarchy multi-selection with batch actions.

Improvements
  - WAD Comparator / Replaced the Start Comparison button with a Monitor-style action card aligned beside Analysis Strategy.
  - Explorer & Comparison Results / Simplified the empty preview caption and unified pane splitters to a 2px hairline matching 3D Studio.
  - Explorer / Routed Ctrl+F to the custom Luxury Obsidian Find bar, added Find and Word Wrap buttons to the code inspector header, and fixed clipped SearchPanel input styling.
  - Output Console / Tightened log level spacing and added a clean separator between the level tag and message.

Bug Fixes
  - Explorer / Moved comparison backup JSON deserialization and tree construction off the UI thread so large backups load smoothly without freezing the interface.
  - Comparison Results & Explorer / Grouped WAD containers by full path while displaying concise filenames for Game WADs and relative Plugins\ paths for plugin archives (e.g. assets.wad).
  - Comparison Results / Enabled Ctrl+Click, Shift+Click range selection, Ctrl+A, and batch context menu actions in the Hierarchy tree.
  - Explorer / Restored exporting directly to the configured Default Extraction Directory without prompting for a folder on every export.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.1

HOTFIX UPDATE
This hotfix restores archived comparison backup browsing inside Explorer in RESULT mode, brings back native full-row multi-selection and context menu actions across the Explorer tree and GridView Gallery, expands the 3D Studio viewport edge-to-edge with scrollbar and toggle polish, and upgrades Notification Hub and Output Console visual feedback.

Improvements
  - 3D Studio / Expanded the 3D viewport and timeline deck edge-to-edge with hairline dividers, a softer obsidian viewport background, and borderless active toggle icons.
  - Notification Hub / Added unread visual hierarchy with NEW badges, dynamic category icons, per-category unread counters, click-to-mark-read, and dimmed Read states.
  - Output Console / Removed pill boxes around log levels in favor of clean borderless colored labels.

Bug Fixes
  - 3D Studio / Prevented the Asset Browser scrollbar from overlapping folder count badges and the Add to Scene button.
  - Explorer / Restored loading archived comparison backups directly into the Explorer tree in RESULT mode with status badges, status-grouping toggle, and View Changes context menu action.
  - Explorer / Restored native full-row Ctrl+Click, Shift+Click range selection, Ctrl+A, and batch context menu actions across both the Explorer tree and GridView Gallery.
  - Explorer / Added full Explorer context menu actions to GridView Gallery cards and fixed clipped hover borders with crisp rounded 10px corners.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.2.0.0

MAJOR UPDATE
This major release completes the full migration of AssetsManager from WPF to Avalonia UI 11.2.5 on .NET 10, introducing the Luxury Obsidian IDE redesign with native Windows 11 dark titlebars, a PakForge-inspired Asset Explorer, a unified Monitor Suite, a rebuilt 3D Studio and Chroma Library, a redesigned 3D Mesh Analyzer, and deferred diff loading—alongside a comprehensive stability pass across Explorer, Comparator, Diff Viewers, Audio Player, Hash Guessing Lab, Manage Versions, and Asset Watcher.

New Features
  - UI Engine / Migrated the entire application from WPF to Avalonia UI 11.2.5 on .NET 10 with native Windows 11 dark titlebars and the Luxury Obsidian IDE design system.
  - IDE Shell / Added a default-collapsed navigation sidebar, resizable bottom Output Console, and global keyboard shortcuts (Ctrl+1-7, Ctrl+B, Ctrl+L, Ctrl+,, Esc).
  - Explorer / Added PakForge-inspired color-coded file and folder icons by asset type and extension, collapsible per-client Favorites, and IDE-style Pinned Tabs with Dual View split.
  - Explorer / Added a native WebView2 host for WaveSurfer.js audio playback and WebM/MP4 video previews without WPF interop.

Improvements
  - 3D Studio / Rebuilt 3D Studio and Chroma Library 1:1 in Avalonia with workspace tabs, Asset Browser search, Project Files tree with recursive lazy-loading, floating compact viewport toolbar, Timeline emitter filtering, full collapsible Inspector, and Reference Chroma family comparison.
  - 3D Mesh Analyzer / Redesigned the SKN Diff window with a docked right-hand collapsible Inspector (View & Comparison, Camera & Capture, Vertex Inspection, Mesh Parts), crisp rounded viewport framing, and zero-flash pre-analyzed loading.
  - Diff Viewers / Added a deferred Luxury Obsidian loading window for DATA, IMAGE, and SKN diffs that only appears when preparation exceeds 150ms and smoothly tracks real stages to 100%, with crisp rounded editor cards and high-contrast amber Word-Level diff highlights.
  - Comparison Results / Styled the NEW, MODIFIED, REMOVED, and RENAMED filter pills with per-status semantic tints and enabled instant full-row single-click expand/collapse across all tree views.
  - Monitor Suite / Unified all seven tabs (Dashboard, Watcher, History, Tracker, Versions, Backups, API Center) with consistent action cards, version tag badges, segmented sub-tabs, inline pagination, and borderless empty states.
  - Dashboard / Rebuilt the Monitor Dashboard into a 4+2 bento telemetry layout for PBE Server, Core build, Hash Database, System overview, Asset Watcher, and Asset Tracker.
  - Manage Versions & Backups / Added selectable cards with curved accent strips and Ctrl+Click multi-selection, uniform action cards, and literal locale chips (es_ES, es_MX, en_US, tr_TR).
  - History / Added direct archived diff inspection (View Diff icon action) across WAD Comparisons, Watcher History, and Saved Diffs.
  - Asset Tracker / Switched to a responsive full-width 4-column card grid with top-right status badges and placeholder states.
  - API Center / Restored dynamic per-tab action cards (Fetch Sales, Fetch Mythic, Fetch Pass, Fetch Catalog, Check Images, Download Page, and Export PNG) with conditional Event Pass configuration.
  - WAD Comparator / Redesigned the Analysis Context header with a Directory | WAD File switcher, aligned Quick Pick selectors, full Metadata panel, and Smart Sync.
  - Model Viewer Launcher / Styled the Open Project and Enter Studio launcher cards under the Luxury Obsidian theme and normalized recent project paths to prevent duplicate entries.
  - Status Bar / Refined active task indicators with clean borderless progress percentages, a discreet hover-accented cancel icon, and immediate cancellation status feedback.
  - Settings & Help / Opened Settings and Help as dedicated modal windows so active Explorer or 3D Studio sessions stay intact, and updated About with the official AssetsManager logo.
  - Utilities / Refreshed Audio Player, Image Merger, Universal Converter, Notification Hub, and Quick Notepad under the unified dark theme.
  - Audio Player / Auto-select the first track when pressing Play with nothing selected and allow double-clicking a track to play.
  - Image Merger / Disable Clear All and Export buttons when no images or preview are ready.
  - Universal Converter / Disable Clear All when empty and allow clicking the drop zone to browse files.
  - Image Diff / Add Ctrl+0, Ctrl++, Ctrl+- zoom shortcuts and double-click to reset zoom.

Changes
  - Moved the release history from AssetsManager/changelogs.txt to CHANGELOG.md at the repository root as a single source of truth embedded into Help > Changelogs.

Bug Fixes
  - Shutdown / Fixed closing via the X button leaving background processes running when Minimize to Tray was enabled; minimizing still hides to tray as intended.
  - Startup / Fixed Windows 11 empty window outlines on startup and background UI-thread crashes when updating Home path readiness badges.
  - Comparator / Restored post-comparison auto-save to History, auto-report generation, and auto-extraction pipelines, and fixed archived JSON backup chunk resolution and Reload Hashes re-resolving unknown hex hashes.
  - Explorer / Fixed single-click folder expansion across all trees, hid the Breadcrumb bar when no node is selected, fixed Watch in Asset Watcher and Favorites tree paths, and prevented tab/favorite icon clicks from triggering unintended selection.
  - Audio Player / Fixed ObjectDisposedException on WebView2 playback messages and restored seek slider dragging via tunneling pointer handlers.
  - Diff Viewers / Fixed Wipe, Fade, and Cut alpha compositing in Image Diff, cross-thread UI mutation in SKN Diff, and Ritobin diff formatting for local .bin files.
  - 3D Studio / Fixed GPU renderer cleanup on OpenGL context deinit, 4K snapshot WriteableBitmap memory leaks, Chroma Library source path persistence, T-Pose binding detachment, WASD focus-loss key sticking, and gizmo pointer-capture loss.
  - Backups / Removed the premature progress bar above the backups list and deferred operation/status-bar activation until after confirming the storage dialog so cancelling no longer leaves the Cancel button stuck.
  - Monitor & Notifications / Fixed cross-thread SolidColorBrush crashes in MonitoredAsset, restored Update Now notifications and Notification Hub auto-close on action, restarted background monitors when saving Settings, fixed Sales filtering and LCU disconnect token cleanup, and stopped unshown ProgressDetailsWindow timer leaks.
  - Hash Guessing Lab / Wired BIN/RST guessing and Unknown Scan progress reporting to the global Status Bar and Progress Details window.
  - Asset Tracker / Fixed Pending items prematurely loading CDN images before scanning by binding thumbnails strictly to verified Thumbnail URLs and unsubscribed category handlers on unload.
  - Manage Versions / Fixed locale toggle labels stripping underscores and restored manifest publication dates.
  - Notifications / Dispatch tray alerts safely on the UI thread and close the Notification Hub while highlighting News when opening a news alert.
  - Comparator / Report failed or missing-file WAD comparisons as errors instead of "no differences found".
  - Audio Player / Validate track URLs, stop playback cleanly when loading playlists, and prevent audio from starting after closing the window.
  - Diff Viewers / Prevent crashes when searching backward in empty documents or toggling Word-Level Diff in Inline mode.
  - Logs / Fix clickable path slicing when the link label differs from the logged path.
  - 3D Studio / Ignore cancelled folder expansions instead of crashing the project browser.
  - Image Merger / Fix concurrent preview cancellation races and support uppercase .TEX and .DDS file extensions.
  - Dialogs / Respect single-line input mode so Enter confirms prompts and auto-select pre-filled text on open.
  - Universal Converter / Switch the Convert All button label to "Processing..." while conversions are running.
  - Image Diff / Center toolbar and slider zoom on the active panel in Side-by-Side mode, refresh Slider split bounds when switching batch image sizes, and log timeline exports.
  - Diff Viewers / Guard deferred diff-map redraws against cleanup or mode switches.
  - News Center / Prevent slow article or banner loads from overwriting newly opened articles and disable category switching while loading.
  - SKN Diff / Prevent Combined Mode from toggling on single-sided new or removed models.
  - 3D Studio / Reset timeline loop and ruler drags if mouse capture is lost.
  - Monitor / Guard API fetch and LCU polling handlers against stuck busy states and overlapping checks, and display GitHub rate-limit reset times in local time.
  - Comparator / Guard hash reloads and diff launches against closed windows or unexpected errors.
  - Asset Watcher / Save the initial baseline hash to disk after the first check so updates are not missed after restarting.
  - Asset Watcher / Prevent crashes when adding, removing, or clearing watched assets while an update check is running.
  - Asset Watcher / Store unique cache filenames per monitored asset path so files with identical names do not overwrite each other.
  - Manage Versions / Delete only the selected client category manifest file when League Client and Game Client share a version filename.
  - Manage Versions / Guard version fetches, installation refreshes, and temp cleanup against unhandled async errors.
  - Explorer / Handle malformed or unsupported audio banks safely without crashing or leaving nodes stuck on "Loading...".
  - Explorer / Prevent image previews from failing when a configured LoL client directory is missing or moved.
  - Audio Diff / Route clicked .wpk packages as WPK audio instead of parsing them as BNK banks.
  - Explorer / Fix Smart Export for loose local files (textures, data, JS, Lua, and audio) instead of skipping them silently.
  - Hashes / Synchronize hash cache reloads and clear disposed memory-mapped accessors to prevent crashes during reloads.
  - Video Export / Allow WebM-to-MP4 transcoding to succeed on threads already initialized in STA COM mode.
  - Explorer / Preserve active search filters and match highlights when expanding SoundBank nodes.
  - Explorer / Guard media WebView2 initialization against closing or cancelling previews mid-load.
  - Explorer / Hide the Favorites toolbar toggle when browsing local directories or backup comparison results.
  - Parsers / Validate stringtable data bounds and truncated TRENC entries instead of crashing or reading past the buffer.
  - Manage Versions / Cancel sibling bundle downloads immediately on failure and fix file progress counting for resized files.
  - Settings / Include the default 60-minute interval in the Asset Tracker frequency selector and reset Data Export Format on Reset Defaults.
  - Hash Guessing Lab / Refresh the BIN and RST unknown hash count immediately after a guessing run completes.
  - Hash Guessing Lab / Save resolved hashes to disk before removing them from the unknown list so matches are not lost on cancellation or save errors.
  - Formatting / Prevent the fast JavaScript formatter from inserting raw newlines inside string literals.
  - Comparator / Guard source selection handlers against unhandled async errors and prevent duplicate base WAD auto-syncs.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.12

HOTFIX UPDATE
This hotfix expands GAME and BIN hash guessing patterns in Hash Guessing Lab, fixes UI, audio, SVG diff, and monitoring issues across Explorer, Monitor, Image Diff, and History, and resolves spring physics, gizmo dragging, and particle rendering bugs in 3D Studio.

Improvements
  - Hash Guessing Lab / Substitute synchronized year tokens across paths, project legacy .dds character assets to Jade .tex paths, strip Mat_ submesh prefixes, and cover multi-word esports banner sponsors.
  - Hash Guessing Lab / Pair submesh and sampler anchors with identifier terms from unresolved skin BINs to resolve compound skin and chroma textures.
  - Hash Guessing Lab / Resolve Stat Anvil entry paths with the BIN method.
  - Hash Guessing Lab / Discover compound shader names without separators, derive unknown BIN paths from resolved root entries, alternate zero-padded numbered prefixes, and combine BIN property terms with sibling textures to resolve glued texture names.

Bug Fixes
  - Universal Converter / Disable the Convert All button when no files are queued.
  - Monitor / Show future PBE maintenance as "Starts at HH:mm" instead of "started at HH:mm" and capitalize the dashboard subtitle.
  - Explorer / Update the toolbar mode icon when switching to LOCAL folders or backup RESULT views.
  - Sidebar / Restore the active section highlight after closing the Settings or Help dialog.
  - Manage Versions / Reset the progress timer and ETA when moving between verification and update phases and keep durations beyond 24 hours accurate.
  - Image Diff / Center Side-by-Side mouse-wheel zoom on the hovered panel instead of offsetting images when zooming on the right side.
  - History / Update the visible card title immediately when renaming a history entry.
  - Monitor / Show a pending label instead of year 0001 on newly watched assets, avoid false initial update alerts, and use English labels in Sales and Pass Rewards.
  - 3D Studio / Keep spring physics trailing in the mirrored character direction and preserve spring momentum across animation loop boundaries.
  - 3D Studio / Keep viewport gizmo dragging linear instead of accelerating away when moving models along depth.
  - Explorer / Stop audio playback when closing the active media tab in Dual View or removing the playing track in Audio Player.
  - Home / Prevent dashboard tiles from bouncing when hovering their bottom edge and stop the status icon from pulsing once setup is complete.
  - Explorer / Stop file and folder icons from continuing to spin after loading audio banks.
  - Image Diff / Render .svg vector images properly in single, batch, and local file comparisons.
  - 3D Studio / Align map particle shadows with their mirrored scene positions instead of projecting them onto the opposite side of the map.
  - 3D Studio / Keep front-face culling consistent for mesh and attached-skin particles across mirrored characters, map scenes, and native or fallback shaders.
  - 3D Studio / Keep sun direction and fallback ambient lighting aligned with map space for map particle shaders.
  - 3D Studio / Keep flipped secondary texture scrolling moving in the authored direction on planar ground projections.
  - 3D Studio / Generate mipmaps for the fallback sky image light and assign dedicated texture units to all active shader samplers so PBR characters without a sky cubemap render ambient lighting cleanly without OpenGL sampler collisions.
  - 3D Studio / Isolate sampler, scissor, stencil, and sRGB state in scene capture, map post-effects, and bloom passes so inherited viewport state cannot corrupt screen effects.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.11

HOTFIX UPDATE
This hotfix adds MP4 export, Cut transitions, and zoom-region cropping to Image Diff, expands GAME hash guessing patterns and speeds up GrepWad material and skin scanning in Hash Guessing Lab, improves Asset Tracker bundle discovery, and fixes particle, shader, and rendering issues in 3D Studio.

New Features
  - Image Diff / Export Timeline sequences as H.264 MP4 video alongside animated GIF.
  - Image Diff / Add a Cut transition effect for instant A/B comparisons in Timeline mode.
  - Image Diff / Add an option to crop exported sequences to the currently zoomed viewport region.

Improvements
  - Image Diff / Move Timeline export settings (format, FPS, resolution, upscaling, and zoom crop) into a dedicated popover.
  - Image Diff / Place zoom and reset-to-fit controls in the footer so they work across all comparison modes.
  - Image Diff / Upscale small textures sharply with nearest-neighbor scaling and match the active Dark, Checkerboard, or Light background on export.
  - Image Diff / Add 1s and 1.5s hold presets, 60 FPS export, active filename and resolution-change indicators in Overlay mode, and cancellable export progress.
  - Asset Tracker / Discover and retain _2 and _3 bundle filename variants alongside base and _1 images when scanning numeric bundle ranges.
  - Hash Guessing Lab / Resolve hashed-name character materials, glued submesh and sampler roles (bloom, outline, flipbook, lut, pattern, deform, rma), container channel siblings, and .png/.dds-to-.tex literals in GrepWad.
  - Hash Guessing Lab / Rewrite skin numbers and character-skin prefixes on identical-checksum WAD copies, expand Jade /animations/ and .tex ability icon projections, and add recent 2025/2026 esports banner event prefixes.
  - Hash Guessing Lab / Traverse item icon _jade and autoatlas .tex variants, animation sound-event, stance, and transition links, and gear upgrade, companion theme, and TFT submesh textures.
  - Hash Guessing Lab / Speed up GrepWad skin and material texture scanning while keeping full hash coverage.

Changes
  - Image Diff / Sweep Timeline Wipe from left to right while keeping OLD top-left and NEW top-right with both labels and the divider line visible during transitions.

Bug Fixes
  - Image Diff / Render OLD and NEW labels cleanly in exported GIF and MP4 sequences.
  - Image Diff / Prevent transparent or differently sized assets (such as emotes and banners) from stacking underneath each other in Slider, Wipe, Fade, and exported sequences.
  - Image Diff / Keep differently sized overlays aligned when zooming and panning.
  - Image Diff / Update the Overlay mode title dynamically when switching between Slider, Onion Skin, and Timeline.
  - Image Diff / Resume Timeline playback from the paused or scrubbed position instead of jumping back to the start.
  - Hash Guessing Lab / Include single-word .anm filenames in BIN-referenced animation suffix guessing instead of skipping clips without underscores.
  - 3D Studio / Preserve positive depth-push offsets on attached character VFX meshes so behind-surface layers do not cover lit submeshes or body details in skin previews.
  - 3D Studio / Keep curved missiles with gravity in view by calculating their arc over the flight duration.
  - 3D Studio / Apply particle size before roll on legacy plane quads so rotated non-square effects keep their authored proportions.
  - 3D Studio / Respect authored blend modes on component-driven emitters instead of defaulting them to premultiplied blend state.
  - 3D Studio / Preserve camera forward direction across mirrored map viewports so camera trails and orthographic depth pushes align correctly.
  - 3D Studio / Clamp scene color lookups and unbound shared textures on custom particle shaders so screen edges and missing inputs do not wrap.
  - 3D Studio / Invalidate stale scene color and depth captures after resource clears, resizes, or disabled channels in custom particle passes.
  - 3D Studio / Capture updated scene color after ground effects and before post-color custom particle passes across characters and map effects.
  - 3D Studio / Decode 16-bit half-float shader inputs bitwise so subnormal particle values remain accurate and no longer require the desktop packing extension.
  - 3D Studio / Preserve bind-pose owner transforms, socket attachments, and attached effect meshes when inspecting standalone systems or spells without a clip.
  - 3D Studio / Forward active clip state and playback progress to custom character shaders during map previews so animation-driven surface parameters update.
  - 3D Studio / Support screen-space and separate-alpha UV modes accurately on the fallback particle mesh shader, matching native axis flips and atlas divisions.
  - 3D Studio / Fall back to shader default textures when character or VFX materials omit a sampler texturePath while preserving sampler wrap modes.
  - 3D Studio / Evaluate particle-lifetime KeyedScale and ColorOverLife curves on component-driven emitters instead of freezing them at constant fallback values.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.10

HOTFIX UPDATE
This hotfix expands SKN Diff with vertex attribute comparison and inspection, preserves each actor's VFX and playback when switching characters in 3D Studio, links actor selection to the asset tree, fixes shader and effect rendering issues, and separates current-patch and historical hashes in Hash Guessing Lab.

New Features
  - SKN Diff / Compare vertex normals, UV, colors, tangents and bone data, with per-part details and highlighted affected surfaces.
  - Hash Guessing Lab / Separate current-patch and historical Game/LCU unknowns, with a scope selector for guessing.

Improvements
  - 3D Studio / Reveal and select the corresponding skin in the asset tree when selecting a scene actor.
  - SKN Diff / Inspect affected vertices and normal directions by attribute, focus mesh parts, and keep inspection controls in the viewport toolbar.
  - 3D Studio / Update graphics dependencies for compatibility and reliability improvements.
  - Hash Guessing Lab / Recover unknown UI BIN filenames from their declared scene names.

Changes
  - Hash Guessing Lab / Remove method search from all domains.

Bug Fixes
  - 3D Studio / Keep explicitly opened Systems visible on other actors when character effects are disabled.
  - 3D Studio / Prevent switching actors from replacing the selected character with the previous skin.
  - 3D Studio / Keep Play working for the selected preview when browsing Systems, Clips or Spells folders.
  - 3D Studio / Keep each character's selected System and particles running when switching actors, preserving playback and effect settings.
  - SKN Diff / Explain modified files whose geometry is unchanged and clarify net vertex and triangle counts.
  - 3D Studio / Restore particle effects that failed to load their game shaders on desktop OpenGL.
  - 3D Studio / Keep position-driven material effects aligned with each character when moving it in the scene.
  - 3D Studio / Preserve distortion colors and strength when effects also declare erosion or extra texture layers.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.9

HOTFIX UPDATE
This hotfix adds WebM-to-MP4 conversion in Explorer and Universal Converter using Windows media codecs, improves conversion controls and error reporting, expands hash guessing with skin form metadata, and fixes rendering, particle shadows, and scene selection issues in 3D Studio.

New Features
  - Explorer / Choose Original WebM or MP4 video output for Save (Smart) in Settings, using Windows media codecs.
  - Universal Converter / Convert WebM videos to MP4 with Windows media codecs.

Improvements
  - Settings / Keep video encoding options compact and consistent with the other format preferences.
  - Universal Converter / Match the launcher tooltip to the window title and keep output options visible when mixing file types.
  - Universal Converter / Show conversion failures with error details instead of reporting every batch as successful.
  - Hash Guessing Lab / Use skin form metadata to discover animation names and include nested equipment meshes when guessing textures.

Changes

Bug Fixes
  - 3D Studio / Prevent earlier rendering passes from altering or clipping FXAA edge smoothing.
  - 3D Studio / Preserve hidden model parts in T-Pose and reuse loaded characters when changing selection in the scene tree.
  - 3D Studio / Restore particle shadows lost when slice effects combine erosion with a transparent color ramp.
  - 3D Studio / Keep particle shadow depth offsets aligned with the light when rotating the view.
  - 3D Studio / Prevent stale or incorrect glow when preceding materials disable color writes.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.8

HOTFIX UPDATE
This hotfix addresses critical visual rendering and animation issues in 3D Studio, resolves the loss of audio events for skins with multiple forms (such as DJ Sona), improves navigation stability in the Explorer, and optimizes memory usage in the Hash Guessing Lab, alongside the verification of new hashes.

Improvements
  - Hash Guessing Lab / Improve GAME Custom Texture Build List with model-driven particle names, observed numeric suffixes, shared companion material roles, and cross-character variant modifiers; verify 3 unknown hashes while reducing memory use and preserving existing search priority.

Bug Fixes
  - Explorer / Preserve selection without flicker when clearing filters and start new searches at the top of the results.
  - Audio Banks / Restore event names for champion forms such as DJ Sona by locating their skin metadata in the owning champion's archive.
  - Audio Banks / Automatically link sound banks with variant suffixes, including DJ Sona, in Explorer, comparisons, and backups.
  - 3D Studio / Play the correct animations and facial expressions for each skin form, and remove duplicate form labels.
  - 3D Studio / Prevent previously drawn materials from hiding or changing bloom halos.
  - 3D Studio / Keep particle depth offsets from shifting or stretching effects in orthographic views when using fallback shaders.
  - 3D Studio / Prevent inherited clipping from leaving stale areas in scene captures used by effects and post-processing.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.7

HOTFIX UPDATE
This hotfix update focuses entirely on refining 3D Studio, optimizing texture management to speed up model and effect switching, enhancing visual fidelity across PBR lighting and anti-aliasing pipelines, and resolving critical issues with VFX shaders, animation playback, submesh visibility, and Teamfight Tactics (TFT) skin previews.

Improvements
  - 3D Studio / Reuse unchanged textures when switching models and effects to reduce repeated loading.
  - 3D Studio / Improve PBR skin lighting, wireframe clarity, and edge smoothing while retaining FXAA and SMAA.
  - 3D Studio / Toggle character outlines independently for models and characters placed on maps.

Bug Fixes
  - 3D Studio / Correct scene-depth sampling in game shaders while preserving smooth sampling of scene color.
  - 3D Studio / Restore VFX cubemap reflections and prevent incompatible textures from reusing a previous draw's image.
  - 3D Studio / Prevent VFX game shaders from failing when material parameters use nested buffer indices.
  - 3D Studio / Keep shader variants compatible across stages and bind buffer textures independently to prevent incorrect rendering.
  - 3D Studio / Preserve viewport edge smoothing in UHD screenshots, including MSAA with FXAA or SMAA.
  - 3D Studio / Recover unknown clip and event names from matching animation filenames and graph data.
  - 3D Studio / Correct default animation selection, skip missing animation files, and reset preview parameters when switching clips.
  - 3D Studio / Preserve submesh visibility after temporary events and retain skin materials under PBR-only overrides.
  - 3D Studio / Recognize TFT skins throughout character and VFX previews.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.6

HOTFIX UPDATE
This update improves audio bank previews, sound associations, and exports while preserving nested sound families. It also fixes displaced eye rings and hair overlaps caused by surface VFX in 3D Studio skin previews.

Improvements
  - 3D Studio / Keep surface effects aligned with characters to prevent displaced eye rings and hair overlaps in skin previews.
  - Audio Banks / Preserve nested sound families in Explorer, parsed comparisons, and audio exports.

Bug Fixes
  - Audio Banks / Correct variable-length HIRC fields, reject invalid object boundaries, and prevent Stop actions or circular references from producing incorrect sound associations.
  - Audio Banks / Show decoded object fields in raw BNK previews and comparisons.
  - Audio Banks / Retrieve sounds embedded in events banks from their correct source alongside WPK and audio bank sounds.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.5

HOTFIX UPDATE
This update improves skin previews with PBR maps, emissive masks, and skin-defined outlines. It fixes ground VFX covering characters, animated materials ignoring pause and timeline seeking, and torso deformation with game shaders enabled, including Akali Skin102. API Center also clarifies when catalog images are unavailable.

New Features
  - 3D Studio / Preview roughness, metallic, occlusion and normal PBR maps of skins without explicit materials, including submesh overrides.
  - 3D Studio / Preview skin emissive masks with regular and PBR lighting, including characters placed on maps.
  - 3D Studio / Draw skin-defined character outlines with their colors, masks and camera-scaled widths in Lit mode.

Improvements
  - API Center / Clarify when a catalog item has no saved image URL and disable copying unavailable URLs.

Bug Fixes
  - 3D Studio / Correct character shader vertex masks that could separate the torso from the waist, including Akali Skin102.
  - 3D Studio / Keep animated character materials synchronized with playback, pause and timeline seeking.
  - 3D Studio / Keep ground VFX behind character surfaces, fixing the flat colored overlay in Akali Skin102 Dance.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.4

HOTFIX UPDATE
This update adds INIBIN previews, comparisons, and JSON exports, and makes SKN model differences easier to inspect with surface filters and separate triangle counts. It expands GAME hash search coverage, unifies pending hashes across patches, and improves search counters. It also fixes image atlas decoding, text previews, and persistent skin effects on map characters.

New Features
  - Explorer / Preview, compare, and export INIBIN files as JSON.
  - SKN Diff / Show or hide OLD-only surfaces, NEW-only surfaces, and unchanged context with synchronized toolbar toggles.

Improvements
  - SKN Diff / Highlight changed triangles precisely, fade unchanged context with Ghost mode, and show separate OLD/NEW triangle counts in the footer.
  - Hash Guessing Lab / GAME and LCU show resolved and remaining counts for the latest search.
  - Hash Guessing Lab / Dynamic texture searches share filename checks across unresolved links without narrowing coverage.
  - Hash Guessing Lab / Banner event patterns preserve the candidate budget of existing vocabulary searches.
  - Hash Guessing Lab / GAME Basic derives cross-stage shader variants from known shader stems.
  - Hash Guessing Lab / GAME GrepWad resolves companion loadscreens, main-texture submesh overrides, and base skin textures.
  - Hash Guessing Lab / GAME GrepWad and Custom resolve cross-champion textures referenced by dynamic material swap options.
  - Hash Guessing Lab / GAME Banners combines event prefixes and version suffixes across sponsor stems.
  - Hash Guessing Lab / GAME GrepWad resolves ping-wheel highlights and cosplay narrative portraits from UI labels.
  - Hash Guessing Lab / Atlas scans keep hashes already resolved during the current run out of the pending count.
  - Image atlases / Reads all texture pages correctly and rejects incomplete sprite tables.
  - Hash Guessing Lab / GAME GrepWad resolves narrative portraits from UI labels and learned theme names.
  - Hash Guessing Lab / GAME Basic finds Jade child-model textures that retain their parent character names.

Changes
  - Hash Guessing Lab / GAME and LCU keep one pending list across patches and show a single unknown count.

Bug Fixes
  - Explorer / JSON previews and comparisons preserve readable Unicode text and spacing.
  - Explorer / INIBIN and TROYBIN previews preserve property hashes instead of showing unrelated BIN field names.
  - 3D Studio / Map character clips now play persistent skin effects and apply their matching submesh visibility.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.3

HOTFIX UPDATE
This update introduces persistent skin effect previews with manual activation in the 3D Studio and a redesigned Game State control layout. It also expands search coverage in the Hash Guessing Lab (textures, animations, navigation files, and object paths), optimizes overall performance (WAD reads, draw calls, batch loading, and memory allocation), and fixes bugs across the Explorer, 3D Studio model/effect rendering, and language downloads in Manage Versions.

New Features
  - 3D Studio / Preview persistent skin effects with their conditions, including manual activation from Game State.

Improvements
  - 3D Studio / Game State controls feature a single-column layout, requirement guide, and styled manual override badges.
  - 3D Studio / Compact Game State controls merge duplicate buff references and separate manual overrides, with effect names and conditions on hover.
  - Hash Guessing Lab / BIN resolves object paths for map skins and Nexus finishers.
  - Explorer / Recognizes GMESH files even when their names are unresolved.
  - Explorer / Recognizes navigation region files even when their names are unresolved.
  - Hash Guessing Lab / GAME GrepWad finds navigation region files from map geometry references.
  - Hash Guessing Lab / GAME GrepWad finds missing UI atlas textures and portrait names from related sprites.
  - Hash Guessing Lab / GAME GrepWad resolves map navigation SDF metadata paths.
  - Explorer / Keeps large search updates responsive to clicks and keyboard input and avoids redundant tree scrolling.
  - Explorer / Avoids initializing unopened folders when clearing search in large trees.
  - Hash Guessing Lab / GAME avoids repeated vocabulary preparation and container sorting while preserving candidate order.
  - Hash Guessing Lab / GAME Custom reduces repeated WAD reads between animation and texture searches.
  - Hash Guessing Lab / GAME Custom reduces repeated animation lookups and shares BIN reference filtering without narrowing searches.
  - Hash Guessing Lab / GAME Grep learns spell-slot animation names from other characters when clip labels are hashed.
  - Hash Guessing Lab / GAME Grep resolves arena prop textures named after their skin labels.
  - Hash Guessing Lab / GAME Grep finds map textures from material names stored in geometry files.
  - Hash Guessing Lab / GAME Basic preserves learned numeric padding to find more filename variants.
  - Hash Guessing Lab / Reduces temporary memory allocations when checking known GAME and LCU hashes.
  - Hash Guessing Lab / GAME Basic finds navigation region files alongside map geometry and reuses spell names between character variants.
  - Hash Guessing Lab / GAME GrepWad resolves namespaced spell references from preload files.
  - 3D Studio / Repeated map effects share drawing work while keeping independent animation.
  - 3D Studio / Mesh particles render in batches to reduce graphics calls.
  - 3D Studio / Map textures use compressed GPU uploads where supported, preserving authored mipmaps and progressive loading.
  - 3D Studio / Large map effects prepare in smaller batches so the viewport can keep responding during loading.
  - 3D Studio / Reduced repeated curve-table lookups while simulating particle effects.
  - Hash Guessing Lab / Reduces repeated work in GAME GrepWad animation and material searches while preserving path coverage.
  - Hash Guessing Lab / GAME Custom finds shared particle textures referenced by skin materials.
  - Hash Guessing Lab / GAME Basic learns portrait form variants from known skins.
  - Hash Guessing Lab / GAME GrepWad resolves companion theme textures stored outside model tier folders.
  - Hash Guessing Lab / GAME GrepWad learns sibling image layouts to recover banner thumbnails.

Bug Fixes
  - 3D Studio / Fixed oversized character copies in effects that supply their own attached mesh, including Aatrox Skin33 turbines.
  - 3D Studio / Hidden submeshes stay hidden when active persistent conditions conflict or animation events show them.
  - 3D Studio / Skin effects resolve resource mappings declared in linked BIN files.
  - Explorer / Restores the selected file after clearing search, including deeply nested folders, while preserving search-box focus.
  - Explorer / Prevents previous searches or pending navigation from overriding newer searches and manual selections.
  - Explorer / Keeps selection restoration working after switching between filters repeatedly in the same tree.
  - Explorer / Reduces selection flicker when revealing a file after clearing search.
  - Hash Guessing Lab / GAME responds to cancellation during internal animation hashing and Extended preparation.
  - Hash Guessing Lab / Releases unreadable WAD files immediately so later searches can retry them.
  - Hash Guessing Lab / Recovers valid BIN entries from partially unreadable files and reports skipped data.
  - 3D Studio / Restored VFX and visual events attached to parent animation clips, including Ahri's dance.
  - Manage Versions / Updated shared Windows files, including shader caches and Bootstrap, when languages are selected.
  - Manage Versions / Prevented downloading other languages when the selected language has no separate files.
  - 3D Studio / Fixed incomplete alternate appearances when selecting skin forms.
  - 3D Studio / Exposed skin states that switch visible parts, including Evelynn's alternate appearance.
  - 3D Studio / Prevented invalid deformation in map grass and bushes.
  - 3D Studio / Preserved terrain texture placement when map skin data is missing.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.2

HOTFIX UPDATE
Adding new features to the VFX engine, along with improvements and fixes.

New Features
  - Viewer Settings / Choose VFX quality, with High selected by default.
  - 3D Studio / Preview particle shadows on the ground and authored slice effects.
  - 3D Studio / Adjust available flex channels in the Inspector and replay their effect on particles.

Improvements
  - Hash Guessing Lab / Esports banners now use complete names, years, short tokens, longer compound names and fallback sponsor vocabulary.
  - Hash Guessing Lab / Reduces repeated work and memory allocations in numeric searches.
  - Hash Guessing Lab / GAME Custom searches now reuse names discovered earlier in the same session.
  - Hash Guessing Lab / Covers more BIN path conventions and identifiers when learning GAME paths.
  - Hash Guessing Lab / Finds more GAME material textures from modern BIN names and shared sampler roles.
  - 3D Studio / Standalone spell projectiles now use the spell's cast range and fallback missile speed.
  - 3D Studio / VFX quality now controls particle density, simulation timing, trail smoothing, soft particles and distortion.
  - 3D Studio / Spell missiles and standalone projectile effects now follow their authored flight paths, height arcs, circular orbits and 3D pitch orientation.
  - 3D Studio / Reused missile trajectories for smoother playback and seeking.

Bug Fixes
  - 3D Studio / Fixed rectangular camera-facing particles deforming when rotated.
  - 3D Studio / Fixed standalone projectile targets changing after restarting or seeking backward.
  - 3D Studio / Fixed missing Shimmer mesh effects when enabling map decorations.
  - VFX Studio / Closing a map preview during loading no longer leaves temporary effect files behind.
  - 3D Studio / Fixed missile detection when the character BIN is not linked, including player and enemy variants.
  - 3D Studio / Corrected missile target heights and orbit sizes, and kept speed adjustments from replacing authored movement.
  - 3D Studio / Corrected default particle importance and preserved authored simulation flags across playback and seeking.
  - 3D Studio / Fixed facial layers revealing the background through textured and custom-material skins, including Chibi Gwen's eyes.
  - Image Comparison / Fixed Onion Skin adjustment becoming unresponsive after leaving Timeline mode.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.1

HOTFIX UPDATE
Key fixes and improvements following the release of the BIG PATCH, focusing on the VFX engine.

New Features
  - 3D Studio / VFX preview now draws stretched beam meshes and particle-driven segment beams.
  - 3D Studio / Use Open/Add to load multiple project folders with separate trees and shared search; Remove from project preserves files and open scenes.

Improvements
  - 3D Studio / Project Browser groups parent navigation and breadcrumbs in a bordered path bar that keeps the current folder visible on long paths.
  - 3D Studio / Aligned Project Browser header icons and grouped thumbnail and Explorer controls with color-only hover feedback.

Bug Fixes
  - 3D Studio / Removed the duplicate Base and Form 1 choices for Elementalist Lux while preserving the authored form's effects.
  - 3D Studio / Fixed attached VFX using the base model and skeleton after switching character forms, including Elementalist Lux's ice form.
  - 3D Studio / Fixed child effects missing from linked or shared particle files and bone-based children on preview characters.
  - 3D Studio / Fixed ground-layer particle placement and palette handling, including palette colors on projected effects.
  - 3D Studio / Fixed beam segment emission limits, replay resets and child effect targets.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

AssetsManager - League of Legends | v4.1.0.0

MAJOR UPDATE
After more than three long months of development, the biggest AssetsManager update to date has arrived. This release brings a renewed 3D Studio with animated characters, visual effects, interactive maps and expanded Chroma Library tools, alongside a more powerful Hash Guessing Lab and new CDN asset tracking. Improved WAD comparisons, clearer BIN differences, broader audio export options and extensive performance and stability fixes make exploring, comparing and extracting League of Legends assets easier than ever.

New Features
  - Hash Lab / Faster Custom shader and texture searches while keeping the same candidate paths.
  - Hash Lab / GAME guessing discovers directory-named shaders, letter variants and unnumbered texture and animation filenames.
  - Hash Lab / BIN-referenced animation guessing now finds numbered actions with shortened filenames.
  - Hash Lab / Custom texture and animation guessing now substitutes words learned from the same directory to recover additional filenames.
  - Hash Lab / Shortened the completion message to show hashes resolved and saved.
  - Backups / Unified copy and cancellation handling, grouped inventory refreshes, and report failed replacement cleanup accurately.
  - Backups / Overwriting a snapshot now refreshes the list after the operation finishes, without briefly showing an extra backup.
  - CDN Tracker / Grouped the catalog source contract with its implementation.
  - Monitor / Separated watched files from CDN tracking and removed redundant service forwarding and unused dependencies.
  - Monitor / Tracker pagination and its separator now appear only with multiple pages; renamed the API Center heading.
  - CDN Tracker / Fetch Catalog now respects the selected category and queries known IDs and ranges to recover inactive API articles, including skin augments.
  - CDN Tracker / Fetch Catalog now reads only the client API; Check Images verifies saved catalog URLs, with the shared LCU header showing connection, Summoner ID and region.
  - CDN Tracker / Aligned image cards in four columns, matched both tracker status headers and added icons to copy and save buttons with unclipped labels.
  - Asset Tracker / Restored found images plus a batch of up to ten checks, prioritizing failed IDs and filling only free slots with new candidates. Catalog synchronization no longer skips numeric progress or runs implicitly during Monitor scans.
  - Monitor / Removed repeated image ID captions and made tracker action cards equal in width and spacing.
  - Monitor / Aligned CDN Tracker actions with API Center header cards, grouped discovery status and pagination, and unified CDN Tracker scrolling with Monitor.
  - API Center / Added CDN Tracker with category selection, search, image previews, header action cards and paged downloads; the view uses Monitor scrolling.
  - Asset Tracker / Kept discovery in Monitor with independent numeric ranges, local and LCU catalog candidates, full image URLs and separate API/CDN observation times.
  - Asset Tracker / Added bounded retries and cancellation, kept missing images as Not Found for later checks, and retained CDN scans when the client is closed. Client login remains manual.
  - Asset Tracker / Stores history only in its catalog cache; removed tracker history fields from settings and redundant persistence code.
  - Downloads / Cancelled or interrupted asset downloads now preserve existing destination files.
  - Hash Lab / GAME Basic Suite also discovers original PNG and JPG assets shared with the client.
  - Settings / Added Stage visibility alongside Ground, Grid and Sky for 3D Studio.
  - Hash Lab / GAME Basic Suite also finds shorter texture and animation filenames by removing individual name tokens.
  - Hash Lab / GAME Basic Suite finds reused files in companion and map containers, including new skins.
  - Hash Lab / GAME guessing finds more animations and avoids repeated character guesses.
  - Hash Lab / BIN Context now finds more resolver keys, scripts, spells, TFT properties, anvils and game mode entries.
  - Hash Lab / GAME GrepWad now resolves short asset names and checks atlas candidates with less overhead.
  - Hash Lab / GAME GrepWad now learns filename patterns from resolved BIN links, and Basic Suite covers borrowed Jade skin textures and skips repeated numeric variants while preserving coverage.
  - Hash Lab / Added BIN XXH3-64 name guessing and a separate 64-bit local catalog for Explorer previews.
  - Hash Lab / Aligned the BIN XXH3 hash dictionary filename with CDTB.
  - 3D Studio / Added a new home screen with direct project opening, recent projects and Chroma Library access.
  - 3D Studio / Added a resizable Project Files panel with folder navigation, project search and texture previews.
  - 3D Studio / Removed duration labels from the clip tree while keeping the Bind pose label.
  - Viewer / Removed legacy synchronization controls; scene synchronization is managed in the 3D Studio Inspector.
  - Viewer / Models opened from Project Browser now start fully framed, respecting their scale and viewport size.
  - Viewer / Restored the Interactive Studio label and updated the start menu description.
  - Viewer / The start menu initializes only the selected viewer and pauses hidden viewports.
  - 3D Studio / Added scene synchronization controls for submesh visibility, textures, compatible animation loading and playback in the Inspector.
  - VFX Studio / Added Take 4K Snapshot to save the current viewport as a high-resolution PNG.
  - VFX Studio / Ground now uses the same custom logo, size and opacity settings as Load Project and Chroma Library, with live updates.
  - VFX Studio / The character browser now labels each skin entry as Skin or Chroma using its extracted model and textures.
  - Viewer / Skin springs, path-following poses and sockets now guide animated models and attached effects.
  - VFX Studio / Spells now play their cast animation's effects together with the projectile and impact.
  - VFX Studio / Spells that cannot be previewed now say why: Buff, Script, No visuals or Missile.
  - VFX Studio / Accelerating and curved spell missiles now fly, like Galio Q, Mel Q or Fizz R.
  - VFX Studio / Spell missiles follow their authored height: lobbed ones arc down to the ground and wavy ones weave.
  - VFX Studio / With shaders on, map brush takes the grass tint of each rift transformation and sways on its own phase.
  - VFX Studio / With shaders on, map water refracts the scene behind it instead of drawing black.
  - VFX Studio / With shaders on, elemental map decorations rise into place when their rift transformation is selected, like in game.
  - VFX Studio / With shaders on, map brush tints follow the selected Variant, reflective materials reflect the map environment and terrain materials use the map terrain paint.
  - VFX Studio / Free map navigation: zoom toward the cursor without getting stuck, move with WASD (Shift faster, Ctrl slower) and double click to fly to a spot.
  - VFX Studio / Maps now switch rift transformations, Baron pit states and decorations like in game, with their terrain, structures and VFX.
  - VFX Studio / Added a collapsible Other controllers section for additional map visibility controls, preserving transformation, pit and decoration selectors.
  - VFX Studio / Particle emitters now respect their authored repeating emission windows and pauses.
  - VFX Studio / Map monsters opened or added over a map stand where the game spawns them, facing the same way (jungle camps, Baron, Rift Herald, every drake in the dragon pit).
  - VFX Studio / Added GMESH and TMESH particle meshes with their authored normals, UVs and submeshes.
  - VFX Studio / Standalone effects wait for their initial textures and meshes before playback, with a bounded wait to preserve short bursts.
  - Viewer / Added SMAA as an alternative to FXAA in preview settings.
  - VFX Studio / Corrected particle material pass ordering, textures and face visibility.
  - VFX Studio / Aligned map shader draw queues with ready pass blending, structure pass layers and transparent double-sided rendering; restored per-vertex preview lighting and removed redundant unindexed program texture aliases.
  - VFX Studio / Scenes can now hold several Characters: add skins with + or right-click in the browser, then pick any of them in Scene Actors or the viewport to edit it.
  - VFX Studio / Added shimmerEmitterDefinitionData parsing with constant driver graph evaluations for modern mesh particle systems.
  - VFX Studio / Added a styled form selector for compatible champion skins with authored submeshes, textures, animations, and VFX.
  - VFX Studio / Shaders, champion VFX, map VFX and map structures start off on every launch; turn them on when needed.
  - Viewer / Skybox cubemap now loads dynamically from League Map11.wad.client, completely removing the bundled Resources/Scene directory (-16.8 MB).
  - Viewer / Consolidated Skybox cubemap and stage ground loading into SceneElements, eliminating redundant factories and obsolete texture caches.
  - Viewer / Added Skybox toggle to Environment controls in the main 3D viewer matching VFX Studio.
  - VFX Studio / Improved map camera framing and presets to properly frame map dimensions, added Fit to view affordance, and fixed camera presets (Orbit, Game, Top, Front, Side) to target the map origin instead of world center.
  - VFX Studio / Redesigned Map Look lighting and post-processing controls using ModernTileToggleButton tiles matching the Environment section in Viewer Panel Control, eliminating dead card states and keeping lighting overrides temporary.
  - VFX Studio / Defaulted camera preset to Orbit and aligned Orbit camera framing to front-facing centered view matching Viewer normal, with automatic camera reset upon closing projects or all workspace tabs.
  - Viewer / Restored the classic clean Summoner's Rift square ground stage (ground_rift.dds) for ideal champion model presentation.
  - Chroma Library / Added a removable reference skins source so current and archived chromas can be paired and loaded together for visual comparison.
  - VFX Studio / Animation clips now use authored AnimationGraph identities, composite playlists, and parametric clip selection without duplicating the clip browser in the timeline deck.
  - VFX Studio / Added full Animation Clip playback from each skin's authored AnimationGraphData, preserving mClipDataMap clip identity/order and spawning ParticleEventData VFX systems with authored timing, skeleton attachments, visibility, joint snap, and idle effects.
  - VFX Studio / Added an Exit action that releases the active VFX project and returns to the main Viewer while keeping the studio reusable.
  - Viewer / Browse VFX systems and animations in a skin and BIN tree with on-demand loading.
  - Viewer / Resolved companion and chibi model textures and materials by resolving companion BIN paths, matching WadChunkLink texture hashes, and applying semantic submesh token matching.
  - Explorer / EXTRACT and SAVE now preserve the WAD container folder name and relative virtual path hierarchy for selected subtrees and files, maintaining root archive alignment across assets and data.
  - Hash Guessing Lab / Basename prefix guessing now runs with far lower memory use and faster bounded scans while preserving candidate coverage.
  - Hash Guessing Lab / Running BIN before Swordlist now preserves words unique to Swordlist.
  - Hash Guessing Lab / Restored Custom BIN searches and vocabulary for loadouts, characters and root-level paths.
  - Hash Guessing Lab / Expanded shader guessing and WAD scanning to cover compute shaders (.cs) and modern shader includes.
  - Hash Guessing Lab / Accelerated basename word substitution across GAME and LCU with zero-allocation span hashing.
  - Hash Guessing Lab / Reduced shader vocabulary setup work while preserving the selected shader paths.
  - Hash Guessing Lab / GAME WAD Grep reuses Regalia hash lookups and animation path prefixes to reduce repeated work and temporary strings.
  - Hash Guessing Lab / Reduced temporary allocations in GAME Animation Build List while preserving its candidate coverage and limits.
  - Hash Guessing Lab / Unified BIN and Data BIN basename word searches into a single comprehensive pass with faster candidate checks.
  - Hash Guessing Lab / Texture Build List now checks particle texture and mask variants before its broader family search.
  - Hash Guessing Lab / Clarified the complementary coverage of character DDS/TEX word searches and Texture Build List.
  - Hash Guessing Lab / Added texture families build-list attack in GAME Custom Guess to recover skin texture patterns and material masks.
  - Hash Guessing Lab / Enabled BIN domain selection while keeping RST hidden.
  - Hash Guessing Lab / GAME animation BIN links now recognize companion theme layouts and prioritize nearby cross-skin targets from corpus evidence.
  - Hash Guessing Lab / BIN guessing now covers current community naming patterns, resolves UI component paths, and no longer exposes retired speculative methods or mixes object-path hash domains.
  - Hash Guessing Lab / BIN Context now resolves Character and CheatSet entry paths.
  - Hash Guessing Lab / BIN Context names entries after their BIN file and learns naming patterns from already resolved hashes.
  - Hash Guessing Lab / BIN Context resolves TFT set cheats, TFT set spells, TFT playbooks and summoner trophies.
  - Hash Guessing Lab / Merged duplicated BIN Context options into ContextualStructures.
  - Hash Guessing Lab / BIN names built from game paths now keep Riot casing.
  - Hash Guessing Lab / BIN Context resolves animation event and clip keys from names already used by other characters.
  - Hash Guessing Lab / Fixed the same BIN hash being verified twice with different casing.
  - Hash Guessing Lab / GAME GrepWad names unresolved texture links from the folders and names of their neighbouring fields.
  - Hash Guessing Lab / GAME Basic Suite resolves files that are identical copies of known files reused by another character.
  - Hash Guessing Lab / Removed the hidden standalone GAME Prefixes and Shaders actions, already covered by GAME Basic Suite.
  - Hash Guessing Lab / BIN Context and Schema findings with a high chance of being coincidental are kept as candidates instead of entering the BIN dictionaries.
  - Hash Guessing Lab / Added read-only champion texture and in-memory GAME diagnostics with WAD-local family/content/visual evidence, plus bounded typed BIN-reference candidates and per-run WAD context caching.
  - Hash Guessing Lab / Added background execution and global status bar progress reporting, allowing uninterrupted scans across app navigation with live status and percentage feedback.
  - Hash Guessing Lab / Expanded Game Basic Suite and GrepWad with universal champion asset discovery spanning HD texture prefixes (2x_, 4x_, tft_, sd_), sub-props, 3D meshes, and core animations.
  - Hash Guessing Lab / Calibrated combinatorial candidate budgets to 100M per algorithm, reducing extended and custom suite runtimes by over 80%.
  - Hash Guessing Lab / Added container element synthesis, 64-bit dual-stem cracking, and reflection registration order bracketing for BIN guessing.
  - Hash Guessing Lab / Added bin object lattice discovery for challenge configs, skin gear, damage skins, map chunks, and augments.
  - Hash Guessing Lab / Enhanced BIN animation graph traversal to resolve animation clip names, tracks, masks, and sync groups.
  - Universal Converter now exports WEM and standard audio to OGG, WAV, MP3, or FLAC through vgmstream and FFmpeg.
  - Wad Comparison / Redesigned the Overview dashboard into a modern, symmetrical Patch Intelligence Dashboard featuring Net Payload & Hash KPIs, 6 Game System & Content Domains, Asset Type Distribution with percentage progress bars, Critical Size Impact file tracking, and Top Altered WAD Packages.
  - Wad Comparison / Optimized comparison metrics aggregation (CalculateInsights) into a single-pass O(N) pipeline for instant recalculations with zero UI latency.
  - History Explorer / 'Sync History' now synchronizes bidirectionally with disk, importing new folders and removing deleted ones.
  - Monitor Backups / Optimized snapshot directory measurement with direct Win32 enumeration for fast single-threaded backup loading.
  - GitHub API / Added persistent disk caching, ETag validation, web redirect fallback, and rate-limit backoff to eliminate 403 quota exhaustion on VPNs and shared IPs.
  - VFX Studio now applies authored stencil masks so clipped particles and meshes render without visible mask geometry.
  - VFX Studio now reconstructs animation ParticleEventData sequences, resolves their ResourceMap effects, plays resolved events with authored start/kill timing, and separates optional preview loops from emitter lifetimes.
  - VFX AttachedMesh emitters now resolve only their authored owner submeshes with the champion skin scale; unresolved owner context renders no proxy model.
  - VFX Studio now activates OpenGL only while visible, keeps folder/BIN scanning independent from GPU startup, creates its render session on the first selected system with a valid context, scopes one loading/resource cache to each Viewer, and releases OpenGL, decoded texture, mesh, animation, and index resources when the Viewer closes.
  - VFX Studio / Reduced per-frame render and child-simulation allocations by reusing queue, grouping, lineage, and dynamic ribbon buffers without changing authored draw order or playback limits.
  - VFX Studio / Hidden previews now stop their continuous OpenGL frame loop while retaining reusable GPU state for instant resume.
  - VFX Studio / Added a neutral Stage display option with a dark floor, subtle metre grid, major sections, and distance fade alongside Grid and Ground.
  - VFX Studio / Reorganized BIN parsing into dedicated system, animation, resource, value, and schema services without changing supported VFX behavior.
  - VFX Studio / AnimationGraph clip timing now retimes the character pose with mTickDuration so attached particle events and joint cues stay synchronized with the animation.
  - Viewer / MAPGEO now has a dedicated scene pipeline with project-to-WAD asset resolution, authored geometry/material semantics, 64→1024 texture waves, layer-0 backdrop grouping, mirrored world coordinates, isolated OpenGL renderers, one shared authored placeable snapshot, Map/MapSkin/MapContainer variants, and structures/level props with shared SKN/SKL/ANM, AnimationGraph idle playback, GPU skinning, authored materials and transparent sorting instead of routing map content through champion ModelParts.
  - Viewer / MAPGEO Lit mode now renders the game's own shader permutations from ShaderCache with authored pass textures, lightmaps, fog, material parameters and render state, while keeping safe preview fallbacks and alternate view modes.
  - Viewer / Moved DXBC reflection and DXBC→SPIR-V→GLSL translation into the dedicated AssetsManager.Shaders library, using the `ShadowDusk.HLSL` NuGet runtime for vkd3d-shader instead of shipping a project-owned native bridge.
  - Viewer / MAP scenes now apply authored screen-space SSAO, edge-aware blur, depth/height fog and depth of field after scene VFX, while reusing the shared framebuffer capture path used by VFX soft particles and distortion.
  - VFX Studio / MAP projects now load through the unified Studio tree, composing backdrop, animated structures and map particle VFX with MAP-specific framing, semantic selection and symmetric CPU/GPU teardown without a separate main-Viewer MapGeometry loader.
  - Viewer / MAP Outliner authored chunk→placeable order, resolved labels/classes, type icons, chunk/item visibility eyes for drawn content, inherited hidden state, repeatable camera focus with a 1500-unit reach, and a depth-independent 60-unit wireframe marker.
  - Viewer / Model materials now animate BIN-authored vertex waves and Fresnel noise when the material declares those features.
  - Viewer / Model materials now apply BIN-authored Fresnel, masked emission, and simple dissolve transitions alongside animated scroll and flow textures.
  - Viewer / Ignore un-tinted static white additive placeholders in iridescent material graphs so champion skin layers do not wash out the base diffuse texture.
  - Viewer / Champion skin iridescence now uses BIN-authored LUTs, masks, Fresnel alpha, and localized texture transparency without overbrightening the diffuse layer.
  - Viewer / Render the editor ground grid behind transparent champion layers so it blends as a world-space guide.
  - Viewer / Champion previews now start from the authored directional/ambient lighting split without an implicit fill light, while Studio lighting controls remain available for explicit overrides.
  - Viewer / Ground and sky scene textures now use unlit sRGB rendering and preserve image alpha when scene opacity is adjusted.
  - Viewer / Project Browser can load multiple selected animation files from its context menu.
  - Viewer / Champion skin materials now resolve WadChunkLink texture paths.
  - Viewer / Champion skin submeshes now resolve material overrides from dependent BIN files, including Pyke Skin45 W_Fins texture assignments.
  - Chroma Library now groups variants by their source skin with family selection and a persistent selected count.
  - Viewer models can now be selected directly in the viewport and moved along XYZ axes with a transform gizmo, including CTRL toggles and SHIFT ranges.
  - Viewer can now auto-arrange selected models from left to right around the scene center using their model-list order.
  - Tree explorers and Grid View now support SHIFT and CTRL+SHIFT range selection.
  - VFX Studio / Extended the filtered BIN audit with emitter importance, spawn volumes, motion values, child links, and decoded mesh bounds for reproducible scale and placement diagnostics.
  - VFX Studio / Added multi-layer Emitters / Layers timeline deck matching Riot editor layout, placing Master VFX System bar at Row 0 with emission delay markers for secondary emitters.
  - VFX Studio / Added per-emitter visibility toggles so individual particle and mesh layers can be isolated in the viewport during playback.
  - VFX Studio / Added automatic dependency resolution from BIN headers (PROP v2+ Dependencies) to recursively pre-load companion sub-systems, static meshes, textures, and sounds.
  - VFX Studio / Added CPU skinning for authored `.skn + .skl + .anm` particle meshes and indexed skeleton/animation resources from extracted WAD trees.
  - VFX Studio / Enabled full camera interaction parity (Orbit, Pan, Shift turbo zoom, Ctrl precision zoom, cursor indicators) matching 3D Model Viewport.
  - Viewer / Added selectable VFX playback with play, pause, stop, and speed controls.
  - Viewer / Added a Close 3D Models action that returns to the model selection screen and releases the active 3D workspace.
  - Hash Guessing Lab / Added interactive sub-algorithm checkboxes and Select/Deselect All tools per attack suite, allowing granular single-attack execution alongside instant single-click actions.
  - Hash Guessing Lab now shows every GAME and LCU match as soon as it is discovered.
  - Hash Guessing Lab / Added a dedicated 'Search Unknown Hashes' action to scan local WAD files and build the unknown hash dictionary independently.
  - Hash Guessing Lab / Added a dedicated Banner Guess action for esports sponsored banner hashes.
  - Hash Guessing Lab / GAME WAD grep now follows animation BIN `mAnimationFilePath` WadChunkLinks and derives contextual `.anm` GAME candidates from the known path corpus, including skin-number variants.
  - Hash Guessing Lab / Added cross-champion dynamic animation stem learning to GAME WAD grep and special skin scans, deriving global action tokens, transition sub-actions (_to_), and clean suffixes from known animation paths.
  - Hash Guessing Lab / GAME shader guessing now discovers executable-referenced HLSL families and immediate `_0` variants for generated platform targets.
  - Hash Guessing Lab / Added the GAME Custom Guess button with a focused BIN-basename wordlist attack using deterministic 30,000-entry build lists.
  - Hash Guessing Lab / GAME Custom now also targets deterministic basename substitutions from `data/*.bin` paths.
  - Hash Guessing Lab / GAME Custom now also targets deterministic basename substitutions from character `.dds` paths.
  - Hash Guessing Lab / GAME Custom now includes character `.tex` substitutions and deterministic basename word addition.
  - Viewer / Added configurable ground logo opacity in General settings.
  - Viewer / Added a configurable ground logo size in General settings.
  - Viewer / Model submesh visibility now follows authored skin metadata instead of inferring hidden VFX parts from their names.
  - Viewer / Authored black material masks no longer become an unmasked white Fresnel overlay on champion models.
  - Viewer / Texture selectors now include primary textures resolved from shared or base skin paths.
  - Viewer / Added a transparent ground logo overlay that preserves the original image resolution.
  - Added independent BIN and RST hash discovery with typed local inventories, same-file BIN evidence, contextual RST strategies, and automatic persistence.
  - BIN differences now show only semantic object and property changes with resolved paths.
  - Added centralized and persistent tracking of unknown hashes in hash_lab/unknowns.txt, merging historical unknowns with live WAD scans.
  - Integrated advanced LCU TFT patterns (24 different path combinations) inside LCU Advanced guessing suite.
  - Enhanced numeric variant guessing to support padded formats (2-digit D2 and 3-digit D3 layouts).
  - Added Prefix Attack (check_basename_prefixes) inside GAME Extended guessing suite to target tft_, 2x_, sd_, and other common prefixes.
  - Hash Guessing Lab / Added automatic LCU directory mirroring and modern client Sanctum, Gacha, and Reward Tracker pattern attacks to LCU Basic guessing.
  - Hash Guessing Lab / Expanded LCU Custom guessing with dynamic media (WEBM/OGG) and data (JSON) wordlist suites automatically derived from the known hashes corpus.
  - Hash Guessing Lab / Added the Universal Plugin Modifier attack to LCU Custom, automatically applying Riot UI states, tiers, and layout modifiers across all client plugins.
  - Hash Guessing Lab / Added the Scoped Plugin Engine to LCU Custom, executing intra-plugin directory cross-products and contextual vocabulary substitutions.
  - Hash Guessing Lab / Redesigned interface into a Master-Detail architecture with modular algorithm selection, real-time search filtering, and centralized WPF Themes templates.
  - Comparison Results now include a Results tab showing the export status of each new asset (EXPORTED / FAILED / QUEUED) with batch Extract and Save actions.
  - Comparison Results now offer direct access to the output folder of any exported asset.
  - Added a News section with categorized Riot news feeds, search filtering, and full article reading.
  - News / Added optional background news discovery with its own timer in Advanced settings, notifying through a dedicated NEWS category in the notification hub with click-through to the article.
  - News / Feeds are now limited to the 10 most recent articles per category, reducing transfer and memory usage.
  - News / The feed cache no longer auto-expires; lists are refreshed only on demand (Refresh button or notification click-through).
  - Notifications / The hub's Clear button now removes only the notifications of the active category tab instead of everything.
  - Image Comparison / Timeline Mode: new playable frame sequence that animates the OLD-to-NEW transition with Forward / Round trip shapes, 1-4 repeatable cycles, Play/Pause, Stop, Loop and manual frame scrubbing (Space shortcut).
  - Image Comparison / Timeline Mode: added Wipe and Fade transition effects, selectable in the transport bar.
  - Image Comparison / Timeline Mode: added zoom controls (25%-400% slider, +/- buttons and reset to fit) synchronized with wheel zoom.
  - Image Comparison / Timeline Mode: export the frame sequence as an animated GIF with a configurable hold time per state (2s-5s; the total stays an exact multiple of it - 2x per cycle Forward, (cycles+2)x Round trip - while the short 0.5s wipe/fade is folded into the state boundaries), FPS (12/24/30) and size (1024px, 2048px or original resolution), with Floyd-Steinberg dithering for smoother gradients, following the selected sequence and cycles.
  - Image Comparison / Timeline Mode: OLD/NEW badges identify which image belongs to each side of the transition, both on the viewport and baked into the exported GIF.
  - Core / Centralized the GIF sequence export pipeline (frame sampling, sequence mapping and encoding) under ImageExportUtils.
  - Monitor / Version Manager: Fetch Versions now flags newly discovered manifests with an inline NEW tag (icon + text) next to the publish date.

Improvements
  - Hash resolution / Removed unused BIN resolution metadata while preserving catalog lookup and hexadecimal fallbacks.
  - Hash Lab / Unified hash loading before GAME and LCU guessing, removing duplicate startup checks.
  - Hash Lab / BIN Context resolves DesignerEvent entry paths from their name field.
  - Monitor / Dashboard adds a System card with live indicators, separates status and activity cards and refreshes navigation and empty activity.
  - Hash Lab / Simplified the unknown hash summary and removed strategy and results divider tooltips.
  - Hash Lab / Strategy rows keep their neutral border on hover and focus.
  - Hash Lab / Restored CDTB shader include matching after checking the installed GAME files.
  - Hash Lab / GAME WAD guessing preserves nested animation labels and reaches nested BIN texture scopes and patch overrides.
  - Hash Lab / BIN-referenced animation guessing is independently selectable in Custom GAME.
  - Hash Lab / Custom GAME explores BIN-referenced animation skins and themes without known filename seeds, including compound numeric variants.
  - Hash Lab / Custom GAME learns local filename word variations for animations, textures, augment icons and map pieces.
  - Hash Lab / Custom GAME animation guessing no longer stops its BIN-referenced search at 50 million candidates.
  - Viewer / Studio prepares enabled environment elements on entry, with textures loading in the background.
  - Hash Lab / The results divider now widens and glows on hover like the logger divider.
  - Hash Lab / Added a checklist icon to the Included Strategies heading.
  - Hash Lab / Results have more room by default, with a draggable divider to resize strategies and matches.
  - Hash Lab / Restored the sync indicator and shortened the Run button to leave more room for status messages.
  - Hash Lab / Method and strategy cards use consistent 1.5px outlines without shifting content on hover.
  - Hash Lab / Compact execution controls leave more room for strategies and show progress only when active or available.
  - Hash Lab / GAME Basic now finds TEX textures using image names from the LCU catalog.
  - Hash Lab / Animation Build List prioritizes containers whose BINs reference unknown animations.
  - Hash Lab / Added read-only diagnostics to compare targeted texture and animation guesses against existing methods.
  - Interface / Standard dropdown text now uses an 11 px font size.
  - Interface / The main log now starts expanded and can still be collapsed or resized.
  - Hash Lab / Added small icons to the target, method selection, execution and resolved matches headings.
  - Interface / Added breathing room to shared headers, muted the Hash Lab empty state and removed unused space from methods without sub-strategies.
  - Interface / Unified compact headers in Comparator, Hash Lab, News Center and Monitor; restored Hash Lab fonts, softened method selection and removed estimated runtimes.
  - Hash Lab / Redesigned the workspace with clearer method selection, strategy controls, live progress and resolved results.
  - Hash Lab / Reduced repeated work when guessing reused GAME files.
  - Viewer / Improved compatibility of native shaders used for instanced drawing.
  - 3D Studio / Project Files now shows thumbnails by default, groups Explorer access with navigation and displays texture names above the preview.
  - Hash Guessing Lab / Moved preparation, inventory, saving and export off the UI thread for GAME, LCU, BIN and RST; batched live matches while preserving cancellation results.
  - Hash Guessing Lab / Reduced GAME WAD Grep memory retention by caching only regalia paths that match the current targets.
  - Log / Starts collapsed while keeping the toolbar available to expand it.
  - Project Browser / Squared the panel corners and removed doubled borders beside the sidebar and bottom resize divider.
  - Chroma Library / Compacted the header and selection footer by aligning their actions in a single row.
  - Viewer / Restored the Model Viewer heading with a green Interactive Studio badge, action cards and aligned section headers; compact recent rows scroll within the list.
  - Chroma Library / Opens directly in Viewer after choosing its skins folder.
  - Project Browser / Restored the folder tree, file grid and optional texture thumbnails in 3D Studio.
  - 3D Studio / Refined Inspector synchronization with compact icon rows, clearer labels and highlighted active options.
  - 3D Studio / Removed the separator from the project menu.
  - 3D Studio / Chroma Library now opens from the workspace toolbar and loads variants into Studio tabs or the current scene.
  - Viewer / Ground logos retain their original resolution, with sharper scaled and angled views and clean transparent edges.
  - 3D Studio / Submeshes now use independent compact cards with visibility beside the texture selector.
  - Monitor / Versions now supports Shift-click ranges and Ctrl+Shift-click to add ranges to the selection.
  - VFX Studio / Reorganized Geometry and Map Backdrop with descriptive headings and grouped controls.
  - VFX Studio / Reduced the top spacing inside submesh cards.
  - Viewer / Unified camera preset calculations for the normal Viewer and VFX Studio while preserving their current views.
  - VFX Studio / Select Scene Actors with Ctrl-click or Shift-click and move the selected group with the viewport gizmo.
  - VFX Studio / Timeline groups playback, time and speed on the left and emitter filtering on the right, with Loop enabled by default and T-Pose in the viewport.
  - Viewer / Reduced repeated VFX draw setup and applied recent mouse movement before drawing each frame.
  - Viewer / Left drag now looks around with a stable horizon; Alt + left drag orbits, and WASD moves at 300 units/s.
  - VFX Studio / Reduced map rendering overhead and prioritized camera input while preserving VFX and shader quality and behavior.
  - VFX Studio / Reused repeated shader preparation to reduce initial map and effect rendering stalls.
  - VFX Studio / Prevented continuous mouse input from indefinitely postponing viewport redraws.
  - Settings / Anti-aliasing now uses a single Off, FXAA or SMAA selector.
  - Interface / Unified dropdown text sizing with the Geometry selectors through the shared theme.
  - VFX Studio / Moved motion settings below Scene Actors in the Inspector with a matching section header, keeping the quick preset selector in the toolbar.
  - Hash Lab / GAME learns matching skin and companion theme layouts to expand guessing coverage.
  - Hash Lab / GAME Extended increases capped searches from 15 to 50 million candidates per method.
  - VFX Studio / Compact project toolbar with folder subtitle, contextual actions, an inset asset tree, loading feedback and a Show / Hide Timeline toggle.
  - Viewer / Right-click panning and WASD movement are half as fast by default (Shift and Ctrl still scale them).
  - VFX Studio / Systems automatically choose projectile or trail previews from their effect references and emission data.
  - Viewer / WASD camera movement now works in every viewport at the same pace, not only maps (Shift faster, Ctrl slower).
  - VFX Studio / New backdrop scenes keep the character facing and camera framing while the map appears, and each tab remembers its camera.
  - VFX Studio / Choosing a backdrop opens a separate map and character scene; enabling the chooser no longer loads a map, and champion and map VFX switches keep independent states per scene.
  - VFX Studio / Removed duplicate backdrop visibility buttons and distinguished champion and map VFX icons in the viewport toolbar.
  - VFX Studio / Switching map transformations or Baron pit states is now near instant: shared structures and effects stay loaded and keep playing.
  - VFX Studio / Show the selected character, clip or spell in the viewport header and keep randomness and animation options compact, and move background selection to the viewport menu.
  - VFX Studio / Form selector now defaults to the untransformed Base form, shows friendly variant names, and automatically isolates form-specific submesh geometry to prevent overlapping meshes.
  - VFX Studio / Particle effects now use game shaders when available, including the textures of their custom materials.
  - VFX Studio / Timeline now starts at its minimum height to leave more space for the viewport.
  - VFX Studio / MAP backdrops now reuse decoded textures across stock/game shader paths and retain recently released geometry/textures for faster map switching.
  - Viewer / Rebuilt the MAPGEO loading core around canonical map paths, project-to-WAD asset resolution, flat geometry buffers, StaticMaterialDef semantics, shader defaults, and bounded batch texture decoding without routing maps through SceneModel/ModelPart.
  - Viewer / Removed the retired SceneModel-based MAPGEO loader, CPU terrain compositor and legacy MapGeometry entry paths; MAP project discovery and explicit scene loading are now owned exclusively by VFX Studio.
  - Viewer / MAP scene runtime now memoizes structure animation groups and placement matrices, propagates stale-load cancellation through BIN/texture/ANM reads, and releases already completed skin runtimes plus temporary MapVfx resources when a parallel map load is cancelled.
  - Viewer / Animation player now uses a cleaner grouped timeline, dynamic Play/Stop/Resume control, and compact speed controls while preserving the current playhead.
  - VFX Studio / Added shared Viewer Grid/Ground preferences plus Shaded/Wire/Overlay, camera reset, and standalone system motion controls directly in the viewport toolbar.
  - VFX Studio / Timeline Loop now works across Systems, Clips, and Spells, stays enabled while switching previews, and starts each preview range at 0 through its full duration.
  - VFX Studio / Selecting a standalone System now exits any previously playing Animation Clip and returns the champion preview to bind pose instead of carrying clip animation state into the VFX run.
  - VFX Studio / Removed the manual Soft stop controls from the rig menu while preserving engine stop behavior internally.
  - VFX Studio / Skin browser sections now start collapsed and Animation Clip playback clears stale standalone System emitter diagnostics.
  - VFX Studio / Removed the duplicate preview stats overlay so live particle status stays in the existing viewport header.
  - VFX Studio / Camera framing now follows authored system spawn bounds and preview rig motion, keeping large, offset, missile, and trail effects in view consistently.
  - VFX Studio / Playback now matches behavior more closely with deterministic xorshift32 random streams, Animation Clip cue seed 7331, probability-table singleValue semantics, carried/death child systems, boneToSpawnAt lineage, and deterministic child RNG state.
  - VFX Studio / Timeline seeking now restores bounded quarter-second simulation checkpoints instead of always replaying from zero, preserving particles, RNG, noise, transforms, child lineage, attachments, stop/kill state, and emitter timing while respecting a capped memory budget.
  - VFX Studio / Improved authored mesh and render parity with skinned/simple mesh selection, camera pitch/yaw alignment, material culling, LOCK_ALPHA/color-ramp handling, additive fallback semantics, skinScale-aware bone placement, and single-application system transforms.
  - Viewer / SKN materials now use one authored material pipeline with sRGB texture/tint/output handling across model loads.
  - Viewer / SKN materials now honor authored blend, depth, culling, UV tiling/scroll, wrapping, alpha test, and premultiplied alpha across model loads.
  - Viewer / SKN material effects now preserve simultaneous authored layers independently, including additive scroll, flow, Fresnel noise, transitions with a second state, emission/bloom, distortion, iridescence, channel masks, authored sampler wrapping, and supported vertex deformation.
  - 3D Mesh Analyzer / Mesh Parts now uses a compact HUD layout with clearer change states and quick Show All / Hide All controls.
  - 3D Mesh Analyzer / Mesh Parts now identifies per-part NEW-only and OLD-only triangle deltas with precise topology matching and ownership tooltips.
  - Hash Guessing Lab / Expanded Game Texture Build List learning coverage to capture all attested recurring skin and companion texture patterns.
  - Hash Guessing Lab / Accelerated WAD grep by skipping decompression of known media chunks without path evidence.
  - Hash Guessing Lab / Automatically discovers modern skin material sampler textures and form variants during GAME WAD grep.
  - Hash Guessing Lab / Extended GAME skin guessing to discover modern multi-form texture variants and material overrides.
  - Hash Guessing Lab now resolves modern champion skin submeshes, materials, and loadscreen augment borders.
  - Hash Guessing Lab results table header now maintains theme consistency without visual artifacts during window resizing.
  - Hash Guessing Lab removes an unused GAME vocabulary scan path.
  - GAME Custom basename attacks now share the standard exhaustive substitution engine without truncating source paths.
  - Hash Guessing Lab progress now refreshes at a consistent rate across GAME, LCU, BIN, and RST methods.
  - Explorer and comparison views now reduce temporary path allocations during large scans and result classification.
  - Comparator / Comparison Results search now stays responsive on large comparisons while preserving all existing filters and result views.
  - Monitor / Watcher and History searches now avoid temporary text allocations while filtering.
  - Monitor / Version manifests now load without blocking navigation, while brief backup refreshes no longer flash a loading indicator.
  - Hash Guessing Lab / GAME Custom and Extended now cover every path without global candidate cutoffs while bounding custom vocabularies to 50,000 words and BIN/DDS/TEX/SwordList to 20,000.
  - Hash Guessing Lab / GAME Custom now exhaustively distributes its animation vocabulary in equal rounds across every champion and skin without a global candidate limit.
  - Monitor / Watcher: Preserved active pagination page and synchronized PageInfo display when validating or updating monitored assets.
  - Api Center / Added in-place image replacement with Drag & Drop support and inline title editing for Pass Rewards cards.
  - Monitor / Api Center: Added dedicated Target Client Environment (PBE / LIVE) in Advanced Settings, completely decoupling API service connection and catalog extraction from general explorer preferences.
  - Monitor / Api Center: Added Offline Cache Persistence toggle in Advanced Settings to automatically load and render cached sales, mythic shop, and event rewards without requiring an active League client session.
  - Monitor / Api Center: Improved Pass fetch feedback with clear warning dialogs and cleaner logs when a pass is inactive or temporarily unavailable.
  - Monitor / Api Center: Added bidirectional synchronization between Manual View Pass and Manual Pass ID with automatic selection on fetch.
  - Hash Guessing Lab / Standardized WAD Grep progress feedback to match the application-wide 'Scanning X of Y WADs' format with synchronized percentage and time tracking.
  - Hash Guessing Lab / Optimized dotted BIN scanning in WAD Grep to target canonical Riot loadouts directly with zero memory overhead.
  - Monitor / Version verification now reuses local scan buffers and limits Blake3 output to the required chunk-ID prefix; an explicit diagnostic reports scan metrics when requested.
  - Viewer / Fixed model auto-rotation so the OpenGL viewport updates the model transform continuously while the toggle is active.
  - Viewer / Model animation playback now performs hardware-accelerated vertex skinning on the GPU, improving animation framerates and memory efficiency while reporting incompatible skin data.
  - Viewer / Ignore out-of-range generic dissolve parameters so opaque champion submeshes are not discarded.
  - Viewer / Chroma Library now loads the selected skins folder into Browser Project and makes the explorer visible.
  - Monitor / Reduced Mythic asset metadata loading to the catalogs used by the shop, retaining Nexus Finisher support while removing portrait and event-pass catalogs.
  - Core / Renamed the application identity metadata to VersionInfo and separated version data from view-specific build presentation.
  - Background update checks now notify Experimental builds when a newer downloadable QA commit is available.
  - Background application update notifications now suppress repeats during the current session and expose direct Stable/Experimental actions in Notification Hub.
  - Experimental update installation no longer adds internal extraction progress to Notification Hub.
  - Comparison Results now allow extracting or saving new, modified, renamed and removed assets from their available version side.
  - Comparison Results now validates the selected source side and reports failed exports instead of silently accepting missing assets.
  - Explorer Smart Save now handles standalone WEM files from the local filesystem.
  - News / Manual Refresh now checks for newly published articles and adds them to the unread notification hub.
  - Comparison Results / Results now follows the global New, Modified, Removed, and Renamed filters instead of a separate diff-type selector.
  - Monitor / Version Manager: Fetch Versions now defaults to All and supports optional publication-day filtering for Game Client manifests.
  - Viewer / Skin materials no longer infer transparency from partial alpha in color textures unless the material explicitly authorizes it.
  - Viewer / Maximized viewport now stays above the project explorer so the toolbar toggle remains accessible.
  - Viewer / Ground logo settings now update the active viewport live and after saving, including opacity, size, and path changes.
  - Viewer / Champion skin materials now resolve masked gradient pulse effects from BIN samplers, parameters, and UV scrolling.
  - Viewer / Champion skin texture selectors now show only color textures; material masks and effect maps remain loaded internally.
  - Viewer / Reworked zoom into continuous forward/backward camera movement for models and map environments.
  - Viewer / Map Environment now starts with a closer automatic panoramic framing centered on the playable area.
  - Viewer / Project Browser now starts collapsed and keeps the folder tree synchronized with navigation.
  - Viewer / Project Browser now opens textures and image assets in a dedicated collapsible preview panel.
  - Viewer / Project Browser search now keeps matching files and their parent folder branches synchronized.
  - Hash Guessing Lab / Removed redundant BIN and SwordList basename attacks from Custom Game guessing.
  - Hash Guessing Lab / RST now selects XXH64 or XXH3 and the 38/39/40-bit layout from the detected game version, scans BIN string contexts in RST mode, and cross-references GAME/LCU paths safely.
  - Hash Guessing Lab / BIN guesses now resolve map and UI entry names more accurately while avoiding generic false positives.
  - Monitor / Mythic Shop now resolves images through one catalog lookup covering skins, emotes, wards, icons, portraits, loot, event passes, and nexus finishers.
  - API Center now loads sales, Mythic Shop, and pass caches once per view in background work and reuses them when switching tabs.
  - Monitor / Dashboard now implements IDisposable with proper event unsubscription, releasing service references only when leaving the Monitor view entirely.
  - Monitor / Backups now shows a mini loading indicator with spinning icon when loading backups for the first time, matching the News loading style.
  - News now fetches directly from the official Riot Games Publishing Content API instead of the third-party soraclee mirror, ensuring categories like Esports are always up to date.
  - VFX Studio now labels its preview loop control more concisely.
  - VFX Studio now keeps its workspace focused on the viewport, emitters, textures, and meshes while authored ability sequences continue to play automatically.
  - VFX Studio now presents preview looping as a clear on/off transport control that remains active while changing effects.
  - VFX Studio now automatically plays the complete authored event sequence when a selected effect belongs to one unambiguous composition.
  - VFX Studio now builds one authored render queue across root, child, and ability-composed systems, honoring render phase, pass, stable importance, optional emitter depth sorting, and alpha-only output without leaking OpenGL state.
  - VFX Studio now preserves schema-authored emitter defaults and translates every BIN blend mode through explicit RGB/alpha render descriptors; Multiply particles and meshes keep transparent coverage neutral instead of darkening the framebuffer.
  - Hash Guessing Lab / GAME WAD grep now discovers generated dotted BIN paths from their embedded object identifiers.
  - Hash Guessing Lab / GAME Canonical now follows character templates and exact LCU-to-GAME mappings without duplicate Basic-suite scans.
  - Hash Guessing Lab / GAME Locale Variants now runs GameHashGuesser.SubstituteLang with per-format CheckIter calls.
  - Hash Guessing Lab / GAME Numeric Ranges now uses one GameHashGuesser.SubstituteNumbers call backed by HashGuesser.SubstituteNumbersCore, with basename-only number substitution.
  - Hash Guessing Lab / GAME Extended now reports live progress across skin and chroma group bin generations and builds unknown inventories with real-time WAD tracking.
  - Hash Guessing Lab / LCU unknown hash discovery now reads WAD index tables directly without unnecessary image atlas decompression.
  - Hash Guessing Lab / GAME Extended now runs only skin groups, chroma groups, suffixes, skin numbers, character substitution and the GetCharacters corpus helper; custom attacks are reserved for a separate button.
  - Hash Guessing Lab / Banner Guess now uses catalog-attested sports words and bounded compound variants for faster discovery.
  - Hash Guessing Lab / GAME WAD animation links now resolve BIN clip hashes through targeted `.anm` candidates with lower scan time and memory use.
  - Hash Guessing Lab / GAME special skin guessing now targets only champion WAD containers, eliminating redundant candidate generation on system packages.
  - Hash Guessing Lab / Moved animation action build-list guessing to Game Custom Guess with 10,000 actions while keeping champion BIN guessing scoped to GrepWad isBin containers.
  - Viewer / Project Browser now features a unified context menu on both the tree view and file grid to easily close individual projects or clear the workspace.
  - Viewer / Adjusted default studio lighting to provide realistic 3D shading and highlights when loading models.
  - Viewer / Project Browser file tiles now use the same HoverColor for hover and selection without an extra border overlay.
  - Viewer / Removed the unused WPF lighting objects from the OpenGL viewport; Studio Lighting now has one effective lighting path through the OpenGL renderer.
  - Viewer / Model material effects now classify each BIN-linked submesh conservatively and no longer approximate complex masked vertex deformation as a simple wave.
  - Viewer / Model effects now keep BIN-authored Bloom from overwhelming masked body details.
  - Viewer / Model effects now require an explicit emission signal before applying generic Bloom, preventing gradient/dissolve materials such as Aatrox skin0 from being washed out.
  - Viewer / Model material resolution now recognizes real Scroll/Dissolve/Flow sampler aliases and loads their BIN-referenced dependencies for chroma texture directories.
  - Viewer / Map Environment now selects each map's base visibility layer to prevent overlapping terrain variants.
  - Viewer / Map Environment now automatically loads the selected mapgeo's extracted WAD root into the Project Browser and reuses it for asset resolution.
  - Viewer / Map Environment now resolves modern materials.bin texture WadChunkLinks through the existing path-hash catalog.
  - Viewer / Map Environment now applies per-mesh MapGeo transforms before OpenGL rendering so placed environment geometry remains visible and correctly framed.
  - Viewer / Map Environment now renders baked terrain, FlowMap water and vertex-colored foliage correctly.
  - Viewer actions remain responsive during startup and graphics resources are fully released when leaving the view.
  - Viewer / 4K snapshots now suggest a model-based filename automatically.
  - Viewer / Map Environment now reuses mesh metadata, decodes only the required TEX mip and releases temporary renderer memory, reducing usage across repeated large-map loads.
  - Viewer / Fixed background map clipping on large environments and enabled continuous close-up zoom into terrain streets.
  - Standardized identity header position, padding, and corner radius across Hash Guessing Lab and WAD Comparator.
  - Hash Guessing Lab / Added continuous UI timer ticker and offloaded summary count loading to background threads to prevent UI freezes.
  - Monitor / History: reduced the pagination page size of the Comparisons, Watcher and Differences tabs from 10 to 5 entries.
  - Monitor / Backups: replaced the NEWLY CREATED pill label with a minimal inline NEW tag (icon + text) for consistency with the Version Manager list.
  - Monitor / Version Manager: the manifest list now loads ordered by date descending (newest first), replacing the old alphabetical file-name order.
  - Monitor / Version Manager: standardized the download configuration card to match the Asset Tracker hero card (border geometry, icon boxes, title/description typography and optical text alignment).
  - Image Comparison / Wheel zoom now stays within the 25%-400% range and keeps the zoom slider in sync.
  - VFX Studio / Preserved transparent particle backgrounds across color ramps, billboards, trails, rays, and meshes.
  - VFX Studio / Audited real BIN-driven texture alpha, UV multiplier blending, emitter-space placement, and AttachedMesh fallback rendering.
  - VFX Studio / Corrected additive blend handling and alpha clipping while preserving authored texture output.
  - VFX Studio / Recovered legacy opaque RGB masks for billboard-like effects while preserving authored mesh alpha.
  - VFX Studio / Applied authored `modulationFactor` values from VFX BIN emitters to particle and mesh color output with a neutral fallback.
  - VFX Studio / Corrected ground-mesh orientation so authored ±90° ground alignment is not applied twice.
  - VFX Studio / Honored BIN local-orientation flags in both particle basis selection and quad shader geometry.
  - VFX Studio / Applied particle color textures with their authored colorRenderFlags across billboard and mesh emitters.
  - VFX Studio / Applied authored ValueColor animation, palette gradients, and per-particle color selectors from VFX BIN data.
  - VFX Studio / Kept standalone particle meshes double-sided so thin rotating confetti surfaces remain visible.
  - BIN files and comparisons now use the canonical Ritobin structure with linked dependencies, typed properties, and property-level diff filtering; removed the legacy JSON BIN serializer.
  - VFX Studio now follows declared BIN links from the selected skin root, avoiding unrelated sibling or basename matches while preserving truncated extraction collisions.
  - VFX Studio now places the loop boundary at the final particle frame produced by playback.
  - VFX Studio / MAP project loading now starts from the Studio folder selector, discovers MapGeometry assets without auto-playing content, and loads a map only after explicit selection in the unified browser.
  - Viewer / Project Explorer remains dedicated to model, animation, and image assets; `.mapgeo` project loading has been removed from the main Viewer so MAP ownership is not split across two workflows.
  - VFX Studio / Updated project and asset labels to describe maps, skins, effects, and animations consistently.
  - Viewer / Collapsed bottom dock in Map mode to remove obsolete button and empty spacing.
  - VFX Studio / Removed the incomplete AttachedMesh model-binding and rendering path; these emitters remain identified but are skipped until proper owner-model support is implemented.
  - Viewer / Synchronized model visibility toggle in Scene list to enable or hide all submeshes at once.
  - VFX effects now keep child layers aligned and replay with consistent timing and placement.
  - VFX Studio now restores the complete OpenGL render state, isolates animated mesh buffers, skips unnecessary scene captures, honors authored system transforms, and accepts direct vector birth colors from BIN data.
  - VFX Studio now applies consistent BIN blend modes across rendering and diagnostics without exposing black particle backgrounds.
  - VFX Studio / Removed unused animation-event and sound-event parsing from VFX BIN loading.
  - Viewer services and tests are now organized by animation, models, map geometry, rendering, and VFX domains.
  - Viewer Browser now uses the compact shared breadcrumb navigation.
  - Viewer model rendering now reuses animated mesh buffers and shared textures while releasing GPU resources as models are removed.
  - Viewer models now apply supported BIN-authored scrolling and flow effects to the correct submeshes.
  - BIN Hash Lab now preserves observed casing and requires runtime evidence before promoting Meta Schema candidates.
  - BIN Hash Lab now discovers owner-matched entry names without class-specific whitelists.
  - BIN Hash Lab now preserves unpaired semantic matches as research and extracts embedded function names without partial block results.
  - BIN Hash Lab now verifies entry prefixes only against their owning BIN entry and keeps statistically enriched GAME path matches as non-promotable research.
  - BIN type discovery now uses active Meta Schema inheritance and property-type context while preventing class/property cross-domain promotion.
  - Official hash catalogs, locally verified results, research candidates, and legacy overrides now have isolated persistence and resolution provenance.
  - Notification Hub now filters persistent alerts by category with synchronized unread states, actions, and progress feedback.
  - Viewer now offers direct 4K snapshot capture from the viewport toolbar.
  - Viewer now assigns each model submesh from its exact skin BIN, including hash-named PBE metadata, without guessing loadscreen or mask textures.
  - Simplified BIN processing by separating readable JSON output from audio event extraction.
  - Viewer now measures FPS from completed OpenTK render callbacks and applies its optional 60 FPS limit directly in the OpenGL render flow.
  - Viewer keeps high-definition scene capture exclusively in Studio and delegates genuine aspect-preserving UHD framebuffer output to a dedicated OpenGL snapshot service.
  - Viewer viewport, camera, and toolbar-toggle controls now use a more compact layout with smaller icons.
  - Viewer scene ownership now centralizes part attachment, visual synchronization, visibility, and removal through SceneModel and ModelPart.
  - Viewer MapGeometry now composes masked four-layer terrain materials with their authored world-space tiling and RGB blend parameters.
  - Viewer MapGeometry now reads material samplers, texture paths, wrapping, shaders, and color-only materials directly from materials.bin.
  - Viewer image previews now present a clearer icon-led header with the texture name aligned beneath its title.
  - Backups now include integrity manifests, storage preflight, optional names, preferred-client filtering, sorting, and direct folder access.
  - BIN Local GREP now validates identifier hashes only within direct structures or matching map pairs.
  - Enhanced BIN and Lua hash guessing accuracy with strict syntax validation and binary script manifest decoding.
  - Asset Tracker / Increased card margin to 14px for cleaner grid spacing.
  - Manage Versions / Preserved active page selection when refreshing version manifests via Fetch Versions.
  - Viewer Content Browser now keeps multiple opened WAD projects as separate roots and aligns the project toolbar consistently.
  - Viewer project folders now open with a single click in the Content Browser.
  - Increased Hash Guessing Lab left configuration panel width for improved readability.
  - Enabled text wrapping and custom line spacing for the unknown hashes breakdown label.
  - Extended cancellation match preservation to GAME and LCU guessing domains.
  - Version discovery and manifest parsing now use less memory, handle malformed server data safely, and cancel promptly.
  - Game client verification now uses less memory, runs fully in the background, keeps progress responsive, and uses measured CDN concurrency with bounded adaptive bundle ranges.
  - Relocated shader variants, extension substitutions, and prefix attacks to the Game Basic Suite for faster discovery.
  - Increased final progress hold delay from 100ms to 150ms for smoother visual transitions.
  - The main window now opens wider so dashboard status labels remain fully visible.
  - GAME Extended now tests BIN entry basenames against filtered GAME extensions.
  - Hash Guessing progress now presents phase, checked candidates, matches, and speed in one compact line.
  - GAME and LCU guessing suites now reuse the unknown inventory created by WAD Path GREP instead of rescanning WADs.
  - BIN inventory and content scans now discard non-GAME WAD containers centrally while RST scans retain full container coverage.
  - RST content guessing now resolves text sources from both GAME and LCU WAD path indexes.
  - BIN and RST guessing now streams resolved hashes to the results list and preserves matches when a run is cancelled.
  - BIN/RST Hash Lab / Content scanning now certifies literal strings discovered in the file that owns the target hash (OwningFileString), so findings are saved directly into the verified BIN dictionaries instead of staying as research candidates.
  - BIN/RST Hash Lab / Remaining counters now decrease with every finding, sessions only target the current patch (current.*.txt), and RST inventories capture full 64-bit hashes in addition to masked ones.
  - BIN/RST Hash Lab / Content scans are now bounded by a candidate budget and skip XXH hashing when no RST targets remain.
  - BIN/RST Hash Lab / Verified catalogs now reload incrementally after each run instead of reloading every hash catalog, and conflicting FNV1a collisions are excluded from promotion and reported in internal.collisions.json.
  - BIN/RST Hash Lab / Meta Schema unknown class and property hashes are no longer injected into the BIN inventory as guessing targets.
  - BIN/RST Hash Lab / Game path catalog matches now verify directly as BIN entries and hashes instead of statistical research candidates, covering exact paths, extension-stripped paths, parent directories and skin/set sibling enumeration (skin00-49, set01-29, 5M variant budget); exact catalog strings also resolve full XXH64 RST targets while synthetic variants skip truncated 38-bit RST checks to avoid prefix false positives.
  - BIN/RST Hash Lab / Meta Schema wordset, relation and unique exact name matches now verify directly as BIN field and type names instead of research candidates.
  - BIN/RST Hash Lab / Unpaired structural string references (species links, view controller lists and spell data names without an observed hash pair) now verify directly as BIN entries and hashes (SemanticReference) using the same collision guard that reports conflicting FNV1a forms in internal.collisions.json.
  - BIN/RST Hash Lab / Structural guessing now splits known names into attested words (acronym-aware, Hungarian prefixes dropped) and adds four generation passes on top of the existing recombination: Reduction (a known name minus one inner word), Bigram (sequences along word pairs attested in known names, depth 2-4), Attested Tails (top tokens combined with the commonest attested final words) and Word Swap (a known name with one inner word replaced by a corpus word); every pass prints its own expected chance-match count (probes x remaining states / 2^32) to the log, warns when noise could account for half or more of the hits, and preserves attested casing on the candidate names.
  - Hash Guessing / Removed dead code across the guessing services: orphaned candidate generators and attacks (CheckBasenames, RunPrefixAttack, GeneratePrefixAndShaderCandidates, BuildRankedBasenames, BuildRankedDirectoryList), private persistence helpers never called (GetConfirmedResearchPath, WriteHashViewAsync), a never-used splitter regex, and write-only telemetry surface (run UnknownHashesAtStart, inventory Unknowns/PatchFingerprint, progress DiscardedCandidates/CandidatesPerSecond/ManagedMemoryBytes and the matcher discard counter); persisted enum members and test-covered APIs were deliberately kept for research-file compatibility.
  - Hash Guessing / GAME Extended prefix guessing now also covers tft_ prefixes (tft_, 2x_, 2x_sd_, 4x_, 4x_sd_, sd_), restoring the full prefix set that the removed shader/basename generator previously supplied.
  - BIN/RST Hash Lab / The active Meta Schema dictionary (classes and properties, hash plus name) is now merged into the local known catalogs as hashes.metaclasses.txt / hashes.metafields.txt supplements, so BIN types and fields referenced by any bin are resolved by name immediately and never appear as guessing unknowns; verified research matches still take precedence.
  - Shared GAME and LCU basename substitution now reports live candidate counts and speed during exhaustive searches.
  - LCU Basic Suite now caps basename and basename-word substitution at 10M candidates each, and numeric variant guessing only varies digits inside file names, keeping the suite fast while preserving full-coverage attacks for the Advanced suite.
  - Hash Guessing / GAME number substitution is path-wide again (map11 → map12 folders resolve), while LCU numeric guessing stays anchored to file names for the Basic suite cap.
  - Hash Guessing / GAME skin number substitution now uses combinations instead of permutations, avoiding the larger permutation cross while preserving mixed skin-token candidates.
  - Hash Guessing / GAME chroma skin groups only run for champions attested in the known corpus (all champions are still processed when the corpus has none), and the character list is cached per hash-file revision.
  - Hash Guessing / GAME basename word and word-addition attacks now share a frequency-ranked wordlist (basename words first) and reuse prebuilt formats cached per hash-file revision, so productive words are tried first and formats are not rebuilt on every run.
  - Hash Guessing / GAME Extended now caps the unbounded attacks (character substitution 10M, basename words 10M, word addition 10M, Cartesian cross 10M, skin numbers 5M) so patches with many unknowns no longer hang, while the frequency-ordered candidates keep the same hit order.
  - Hash Guessing / GAME Extended now runs a single focused BIN word attack with data/ paths first (the previous data-bin attack was a subset of it) and caches the five focused wordlists per hash-file revision.
  - Hash Guessing / GAME local skin groups now enumerate combinations by ascending length up to 8 with a 5M candidate budget (real corpus groups never exceed 8 tokens; TFT pet dragons with 20-50 skins stay reachable via the chroma attack), instead of the unbounded 2^n explosion.
  - Hash Guessing / GAME word-attack formats are now ranked by corpus support (most common path patterns first) so budgets cut the rarest formats instead of the alphabetically last ones, yielding more hits per check.
  - LCU V1 Paths now tests localized variants only when their default path is known, keeping the resolver responsive.
  - LCU V1 Paths now avoids generating locale variants already discoverable from installed WADs.
  - Generated hash paths now use exact matching with shared batch processing and avoid repeated hash-file access.
  - LCU V1 Paths now displays resolved hashes immediately while guessing continues.
  - Hash Guessing Lab now shows session targets, resolved hashes, and clear unresolved-history breakdowns.
  - Automated regression coverage now verifies Viewer scene disposal and media-preview cleanup lifecycles.
  - Hash Guessing now reuses indexed corpus data, reduces temporary buffers across GAME, LCU, BIN and RST, and shows live performance metrics.
  - Image exports now use less memory and remain responsive during encoding.
  - Viewer textures now use less temporary memory while preserving their original quality.
  - Asset Tracker now shares one ten-candidate flow between manual and background checks.
  - Asset Tracker now persists per-ID CDN results and checks both JPG and PNG formats.
  - Simplified GitHub issue templates (Bug Report and Suggestion) to reduce input redundancy and improve user experience.
  - Comparison archives now report when history saving begins.
  - Hash Guessing Lab now shows live candidate counts during long guessing phases.
  - LCU Advanced guessing now targets frontend JSON assets with a dedicated vocabulary.
  - Gallery thumbnails now load in archived results and remain cached while filtering.
  - Explorer previews now distinguish unsupported formats from loading errors while keeping dual previews stable.
  - Media previews now switch faster while keeping transitions free of stale frames.
  - Reduced retained memory by loading WAD content, decoded images, and formatted data only when needed.
  - Asset previews and backups now load WAD content more smoothly.
  - Hash validation now shares the existing benchmark project instead of maintaining a separate test application.
  - LCU Basic guessing now includes full basename and basename-word substitution before its plugin and pattern phases.
  - LCU Advanced guessing now targets two-word party image variants with a reduced PNG vocabulary.
  - GAME chroma-group guessing now works offline from the installed skins catalog.
  - Hash guessing now preserves complete baseline coverage before running additional optimized GAME and LCU strategies.
  - Hash guessing now uses dedicated shared, GAME, and LCU strategy components with one centralized save flow.
  - Hash guessing now isolates GAME and LCU WAD discovery while preserving shared unknown tracking and expanded path coverage.
  - Hash Guessing Lab results list columns now automatically resize to perfectly fit the window width.
  - Expanded local files scanning to support additional game assets (audio, animations, models, and scripts).
  - BIN Local GREP now collects entry, class, property, and value hashes from inside parsed PROP/PTCH binary trees.
  - Hash Guessing Lab now separates GAME, LCU, BIN, and RST domains with categorized results and patch-aware inventories.
  - BIN and RST inventories now refresh independently and present dedicated actions with consistent strategy icons.
  - BIN guessing now targets only current-patch unknowns while preserving historical inventories for diagnostics.
  - BIN inventory schema changes now invalidate stale markers and trigger one automatic rebuild.
  - Hash guessing now generates wordlists faster with lower memory usage and updates large result sets in one batch.
  - Advanced hash guessing now prioritizes proven Riot path combinations and avoids redundant candidate attacks.
  - Hash Guessing Lab now separates current, recent, and historical unknowns across patches.
  - LCU GREP now resolves relative, CSS, and HTML asset references from their Riot plugin context.
  - GAME and LCU WAD GREP now parse with fewer redundant scans and temporary allocations.
  - GAME and LCU Basic guessing now avoids duplicate candidate passes while preserving search coverage.
  - GAME Extended now searches base filenames derived from Riot suffix variants.
  - Reduced memory pressure while creating WAD backups and made interrupted saves leave no incomplete history entry.
  - Accelerated Explorer tree loading for large WAD and local folder structures.
  - Improved repeated Explorer searches by reusing the loaded tree index and applying UI updates safely.
  - Redesigned the Hash Guessing Lab interface with a clean Bento Grid layout, real-time statistical tracking of centralized unknowns, and automatic PBE directory configuration from AppSettings.
  - Alternates Bento buttons dynamically between GAME and LCU options panel, optimizing vertical workspace.
  - Added auto-promotion of successfully guessed hashes on execution completion, saving results directly to main hash files.
  - Restructured Home dashboard to use a uniform 4-column Bento grid with a dedicated Riot News tile, giving every card identical sizing.
  - Optimized Home screen text wrapping and card spacing to prevent label clipping across all client modes.
  - Enriched the application navigation, sidebar, and Guessing Lab sections with high-visibility icon sets (cogs, graphs, brains, network).
  - LCU Basic guessing now completes plugin, extension, and built-in pattern searches as independent phases.
  - WAD monitoring and comparisons now use native chunk checksums with faster archive table loading.
  - Audio bank extraction now preserves the original playback/designer order for family groups.
  - Optimized audio event name resolution for champions, skins, and maps by using direct pathing to skip deep recursive searches.
  - Updated vgmstream-cli to the latest version in resources for improved audio decoding.
  - Viewer / Map Geometry Camera: Optimized map geometry (.mapgeo) camera viewport to render an isometric top-down gameplay view at a 50-degree angle and 0.55x distance multiplier, ensuring the entire map is perfectly framed and centered.
  - Explorer / Encrypted Texture Feedback
    * Encrypted Riot esports textures are now identified explicitly in the preview panel instead of being reported as unsupported or failed files.
  - Significantly accelerated hash guessing speed when scanning localized game client containers.
  - Optimized WAD file discovery by searching only inside relevant subfolders (Plugins for LCU, Game for GAME) when they exist.
  - Sound banks (.bnk/.wpk) and standalone audio are now always exported in their original raw format outside the Explorer, preserving byte-for-byte integrity.
  - The global search box now also filters the assets listed in the Comparison Results tab.
  - Export failures no longer stop the whole batch; failed assets can be retried from the Comparison Results tab.
  - Unified the Extract and Save export engine so both act consistently: Extract exports original raw files and Save applies your configured conversions.
  - Manage Versions / Added a Quick Select toggle button for Target Installation to select destination client (MAIN or Backups filtered by preferred environment) when installing client plugins or game files.
  - Comparator / Repositioned file extension badge to top-left and selection checkmark tick to top-right on Results cards for improved visual balance.
  - Notifications / Renamed COMPARATOR tab to TRACKER for dedicated Asset Tracker notifications.
  - Notifications / Removed redundant ISSUES tab from Notification Hub as warnings and errors are already reported in the log console and log files.
  - Home / Standardized every dashboard tile (40px icons, 10.5 labels, 16px titles, 12px descriptions) so all eight cards align perfectly.
  - Home / Status badges (READY / SETUP / MISSING) are now pinned to the right edge of each card header without clipping at any window width.
  - Home / Each card now shows a subtle accent-colored corner watermark of its module that does not affect the layout.
  - Core / PBE maintenance, Automated CDN tracking and background news checks now also run once at application startup, gated by their own Advanced settings and frequencies, so enabled features report updates even when the app is closed before the next timer tick.
  - Update downloads now report smoother progress and handle interruptions cleanly.
  - Asset Tracker downloads now verify file integrity and remove incomplete files automatically.
  - Input and confirmation dialogs now support Enter/Escape keys with automatic focus.

Changes
  - Viewer / Studio starts with Timeline hidden by default.
  - Settings / Stage visibility is grouped with Ground, Grid and Sky in Studio Parameters.
  - Hash Lab / Uses shared caption and panel styles, the existing table style and the main window background.
  - Hash Lab / Exploratory diagnostics now run in C# without Python dependencies.
  - Hash Lab / Renamed BIN XXH3-64 unknown files to match their hash catalog.
  - Viewer / Removed the classic model viewer; 3D Studio is now the only 3D workspace.
  - Viewer / Renamed VFX Studio to 3D Studio with compact entry cards for models, chromas, animations, maps and visual effects.
  - Diagnostics / Added a clip audit to inspect animation names and file sources.
  - VFX Studio / Renamed the champion visibility tooltip to Show/Hide Champion.
  - VFX Studio / Unified toolbar actions for camera fitting, snapshots and playback, removing redundant actions.
  - VFX Studio / Removed emitter editing and BIN saving while keeping effect inspection and playback.
  - VFX Studio / Removed the Reload project button from the project toolbar.
  - Benchmark / Added a MapGeo memory diagnostic that reports WPF geometry, texture, managed and renderer CPU-copy estimates by loading phase.
  - Viewer / Separated scene mesh GPU resources and shared shader source from the main render orchestration.
  - Viewer VFX / Separated texture, scene capture, mesh resource, and GLSL ownership from the particle render orchestration.
  - Image Comparison / Removed the Mathematical Difference Map mode as it became obsolete; the image loading progression now reflects the real remaining steps (acquire 25% - decode 60% - ready 100%).
  - Monitor / Backups: Styled the NEW session snapshot indicator as a HUD technical badge with a 1px border and sparkles icon.
  - Comparator / Renamed internal ComparisonViewMode.Advanced enum value to ComparisonViewMode.Hierarchy for consistency with the UI.

Bug Fixes
  - VFX Studio / Native particle shaders now preserve transparent texture borders instead of stretching edge pixels.
  - VFX Studio / Corrected negative texture scrolling and distortion texture addressing.
  - VFX Studio / Timeline scrubbing now holds playback until release without changing Play/Pause, and emitter controls no longer move the playhead.
  - Hash Lab / GAME and LCU guessing preserve current and historical unknowns and their patch reference when reusing a saved inventory.
  - Hash Lab / BIN Context preserves Base and padded skin paths and resolves resource and item references learned after scanning.
  - VFX Studio / Overlapping transparent particles preserve their draw order when their distances to the camera match.
  - VFX Studio / Effects keep their colors when distortion is disabled or their draw phase requires color.
  - VFX Studio / Effects use the fallback material while a named base texture is unavailable and resume game shaders when it loads.
  - VFX Studio / Map effects and map character clips now include independently referenced particle emission meshes when preparing scene resources.
  - Monitor / Maintenance notices consistently update the server card and overall Dashboard alert.
  - 3D Studio / An incompatible BIN no longer interrupts discovery of the remaining project files.
  - Hash synchronization compares actual local file sizes, preserves larger catalogs and reports failed downloads accurately.
  - Hash Lab / Repeated unknown files retain their detected type during scanning, and GAME property BINs can be searched without a filename extension.
  - Hash Lab / GAME WAD guessing preserves explicit file extensions and resolves relative preload, shader and atlas references correctly.
  - Hash Lab / Resolving one skin's materials no longer skips later skins in the same BIN.
  - Viewer / Studio prepares Sky before its first display and keeps ready environment elements visible during texture updates.
  - Viewer / Studio keeps Ground, Grid, Stage and Sky hidden until a model or scene is loaded.
  - Tables / Removed the white corner where horizontal and vertical scrollbars meet.
  - VFX Studio / Map visibility now follows its controllers, with camera culling and corrected transparent draw order.
  - VFX Studio / Shared particle textures now keep each layer's wrapping without affecting other layers.
  - VFX Studio / Corrected screen-space texture mapping on quads, rays and trails.
  - 3D Studio / The Inspector toggle now returns to OFF when the project is closed or the Studio is exited.
  - 3D Studio / Project Files folders now open with a single click, while Ctrl and Shift remain available for selection.
  - Selection / Right-clicking outside a selected group selects only the clicked item in grids and trees, including comparison results.
  - 3D Studio / Moved the parent-folder arrow beside the Project Files breadcrumb, with spacing from the toolbar tools.
  - Hashes / Valid binary hash caches remain usable when their text catalog is unavailable.
  - Explorer / BIN previews and comparisons now resolve known entry names even when no hash property references them.
  - 3D Studio / Project Files selection now uses the same highlight color as hover.
  - VFX Studio / Corrected mesh and skeleton emission poses, normals and replay when the character pose changes.
  - VFX Studio / Corrected particle emission timing, local motion, child placement, mesh emission and distortion ordering.
  - Explorer / Restored reading and comparison of current PBE material BINs with wide name hashes.
  - Hash Guessing Lab / Fixed excessive memory use when WAD Grep encounters incompatible BIN data.
  - Log / Fixed startup folding and restored the last resized height when reopening with the arrow.
  - 3D Studio / Removed the empty space above the viewport when no scenes are open.
  - VFX Studio / Restored screen-space texture mapping and separate alpha UVs on particle meshes.
  - VFX Studio / Corrected emitter texture scrolling direction on flipped effects and unintended scrolling on meshes.
  - VFX Studio / Fixed soft-particle effects disappearing too early or fading with the wrong color and transparency.
  - Viewer / Restored the original viewport background consistently across Normal Viewer and 3D Studio, including startup.
  - 3D Studio / Startup, opening skins and Fit to view now share the same preset framing without shifting the viewport.
  - Hash Lab / Improved challenge config discovery and TFT loadout resource resolution.
  - 3D Studio / Animation sequences now use their authored pose transitions and preserve original submesh timing.
  - 3D Studio / Switching animation clips keeps the last pose visible while loading instead of briefly showing the T-pose.
  - VFX Studio / Fixed inaccurate soft-particle fading with game shaders in large orthographic views.
  - Viewer / Compressed animations now retain the same pose when seeking backward or replaying.
  - 3D Studio / Restored missing child particle effects from shared skin files.
  - 3D Studio / Spell clips now apply material changes linked to their spells.
  - 3D Studio / Game State now starts collapsed and closes with Collapse All.
  - VFX Studio / Recognized form names on older body materials, removing the duplicate Base entry on Kayn Skin0.
  - VFX Studio / Shaders now load unnamed material textures from WAD files, restoring dark wings and fabrics on Janna Skin67.
  - VFX Studio / Fixed missing body parts with Shaders enabled on skins with large skeletons, including Janna Skin67.
  - Viewer / Auto Rotate keeps the current angle when stopped and shares its behavior between normal Viewer and VFX Studio.
  - VFX Studio / Auto Rotate Character now rotates only the selected scene actors and their effects.
  - VFX Studio / Removed the duplicate Base option on skins that already define their base form, preserving other skins' form choices.
  - Viewer / Skin textures stored by hash remain correctly assigned after updating hashes.
  - Comparator / Refreshing a selected backup now updates Base Version, its directory and Quick Select when returning to the view.
  - Explorer / Leaving the view cancels loading with status bar feedback and releases the tree so returning starts a fresh load.
  - Viewer / Fixed attached effects drifting from moving models with path-following poses.
  - VFX Studio / Additive animation clips retain the model's base pose instead of collapsing it, including Earth Dragon Attack1.
  - Viewer / Sampling animation attachments no longer changes the model's displayed pose.
  - VFX Studio / Fixed effects disappearing near surfaces when fallback shaders use an orthographic camera.
  - VFX Studio / Fixed incorrect mesh colors and fading when erosion or a second texture is used with fallback shaders.
  - VFX Studio / Fixed effects losing transparency and fading when game shaders are enabled.
  - VFX Studio / Preserved texture clamping and repeating rules in custom particle materials.
  - VFX Studio / Preserved particle-driven mesh colors while effects use fallback shaders.
  - VFX Studio / Kept erosion texture channels consistent as effects advance, preventing unintended fading with game shaders.
  - VFX Studio / Fixed color gradients driven by particle age, speed and birth variation in trails, beams and mesh effects.
  - VFX Studio / Preserved effect textures while a declared palette is unavailable, restoring game shaders when it loads.
  - VFX Studio / Fixed solid rectangles in effects such as Aurora's R travel end when an emitter declares a palette without a texture.
  - VFX Studio / Selecting the loaded map in the project tree preserves the current camera view.
  - Viewer / WASD now moves at the same speed in maps, models and map backdrops, regardless of camera zoom.
  - VFX Studio / Short preview loops now restart correctly when one frame crosses a complete cycle.
  - VFX Studio / Particle noise now varies with the effect seed instead of repeating identical motion across effect instances.
  - VFX Studio / Prevented textures and meshes from being mistaken for missing effect dependency files in extracted projects.
  - VFX Studio / Fixed animated particle meshes losing their shape when using game shaders.
  - VFX Studio / Fixed effects attached to particle bones appearing away from rotated meshes.
  - VFX Studio / Effects anchored to particle mesh bones now follow the mesh's changing size.
  - VFX Studio / Corrected effect layering across parent, child and overlapping systems.
  - VFX Studio / Corrected locked alpha masks on particle ribbons and beams.
  - VFX Studio / Restored particle mesh color ramps when using the preview shader.
  - VFX Studio / Moving trails now respect velocity-based emission and authored variable starts.
  - VFX Studio / Playback duration and child particle limits now account for randomized lifetimes.
  - VFX Studio / Beam ends stay on their joints when the effect turns, like Sylas chains, Akshan's rope or Blitzcrank cables.
  - VFX Studio / Scrolling flipbook particles show the neighbouring frames of their atlas like in game, instead of repeating one frame.
  - VFX Studio / Effects that emit for less than one frame now appear at any frame rate.
  - VFX Studio / Spinning particles with angular acceleration turn the same at any frame rate.
  - VFX Studio / Fast moving emitters leave a continuous trail of particles instead of separate clumps.
  - VFX Studio / The fallback heat-haze distortion now matches the game shader, without coloured sheets at zero strength.
  - VFX Studio / Spell missiles now launch where the champion faces instead of to its side.
  - Viewer / Game shaders work again for champions whose shaders changed in the latest PBE patch (Sett, Aatrox, Kayn, Zeri, K'Sante...).
  - API Center / Pass requests now follow the selected client's server configuration without fixed PBE hosts.
  - API Center / Unavailable passes now show a log warning without opening a dialog.
  - API Center / Restored pass rewards loading and prevented upcoming passes from being selected as active.
  - VFX Studio / A System opened from the browser plays where the Character stands, with its rotation and size, so over a MAP backdrop it shows beside the Character instead of at the map's corner.
  - VFX Studio / Mirrored planar effects keep their full footprint and texture orientation over map terrain (Braum R indicators).
  - VFX Studio / Over a map, planar projections land on the map terrain and fade by its height like in game, instead of lying buried or floating on a flat plane at height 0; characters and structures stay in front of them.
  - VFX Studio / Planar projections with alpha erosion dissolve and those with a textureMult layer draw it, like in game, and neither applies the colour ramp the game skips for them (Locke W footsteps, Camille skin32 E indicator).
  - Viewer / Submeshes with only a texture and no material blend their texture alpha like in game and draw in the skin's authored submesh order, instead of a solid background or a dark or white rim (Yunara skin10 chick eyes, Yuumi glasses, Kalista, blade smears).
  - VFX Studio / Planar particle projections now draw on the ground with their authored size, rotation and height fade.
  - VFX Studio / Still and Burst effects start on the ground; switching motion presets preserves a custom height and emission stop time.
  - VFX Studio / Emitters that name no texture no longer draw a white square; like in game they only carry their child effects (Evelynn W mark).
  - VFX Studio / Skins that link more than 32 shared files (Thresh, Evelynn and Akali base skins) load all their effects and materials instead of dropping the last ones.
  - VFX Studio / Particle meshes, animated ones included, use their own vertex colours, so rings, cylinders and swipes fade at their edges instead of drawing hard dark bands (dragon pit mountain transition).
  - VFX Studio / Animations stopped before switching scenes stay stopped when returning.
  - VFX Studio / Effects with endless particles stay visible instead of vanishing after their first moment (Bloom waterfall glow, Akshan E hook).
  - VFX Studio / Map monsters keep their game spawn facing in new backdrop scenes, and map tabs keep the Game camera zoom limits when reopened.
  - VFX Studio / Resetting a map character restores its spawn facing as well as its position.
  - VFX Studio / With shaders on, PBR champion skins are lit by the scene, metallic skin materials reflect the sky, and materials no longer lose textures or vanish (Aatrox Mecha sword).
  - VFX Studio / With shaders on, skin materials whose exact shader variant the game never compiled now draw with the closest one (K'Sante, Kayn and Sett skins).
  - VFX Studio / With shaders on, skins whose materials change with the game state show their resting look: no stray dissolve streaks, and alternate forms stay hidden (Aatrox Skin40).
  - VFX Studio / With shaders on, object-space skin effects such as matcaps stay on champions placed in a map.
  - VFX Studio / With shaders on, glowing skin parts such as swords and runes now shine with the bloom their shaders define.
  - VFX Studio / Inspector: a new Game State section turns on the buffs a skin's shaders react to (in combat, R form...), and skins no longer glow at rest where the game shows no glow.
  - VFX Studio / With shaders on, more skin materials show their game colours and states (colour curves, passive stacks such as Irelia's blades, ultimate tints).
  - VFX Studio / With shaders on, skin effects that shimmer or fade over time follow the game, and bloom no longer overshoots its in-game strength.
  - VFX Studio / Skin forms now show and hide the parts the game swaps for them (Aatrox Primordian's monster head and R sword, Sett's Dark and Gold forms).
  - VFX Studio / With shaders on, skins no longer turn into a white clone or vanish (PsyOps Vladimir, Pyke, Zeri), and skin effects painted with vertex colours show them.
  - VFX Studio / With shaders on, glowing map characters such as monsters now shine with their bloom too.
  - VFX Studio / With shaders on, bloom now spreads into the soft, wide halo of the game's own bloom filters.
  - VFX Studio / Each character in a multi-skin scene keeps its own Game State and bind pose when you switch between them.
  - VFX Studio / With shaders on, VFX drawn with custom particle materials no longer turn invisible.
  - VFX Studio / VFX whose material lives in a linked skin file now draw with it instead of the generic particle look.
  - VFX Studio / Dust, smoke and rings that dissolve over time now draw with the game's own particle shader instead of falling back to the generic look.
  - VFX Studio / Effect parts that last as long as their emitter, such as Akshan's E grappling hook, no longer vanish the moment they appear.
  - VFX Studio / With shaders on, champion and map character VFX with their own material (Akali's W invisibility and more) draw with the game's shader instead of the generic particle look.
  - VFX Studio / With shaders on, map brush no longer disappears and map critters keep their full textures.
  - Viewer / Map critters and skins without a material no longer show stretched, half-missing textures.
  - VFX Studio / Esports banners on Summoner's Rift now show their holders and default flag instead of solid red.
  - VFX Studio / The map Variant selector now shows Default for the loaded map and which map each skin uses, without reloading skins that share it.
  - VFX Studio / Summoner's Rift no longer overlaps every Baron pit variant at once.
  - VFX Studio / Quickly switching map layers no longer mixes structures or VFX from another selection nor moves the Character.
  - VFX Studio / Alpha background now shows a checkerboard instead of falling back to Dark.
  - VFX Studio / Corrected projectile effect orientation so ground offsets stay below flight and upward motion rises correctly.
  - VFX Studio / Corrected Shimmer mesh colors and transforms built from combined drivers.
  - Maps / Material parameter values now take priority over their shader pass values when shaders are off.
  - VFX Studio / Champion materials with two passes draw the second pass in authored order.
  - Maps / Apply authored ambient grid lighting to placed structures and characters.
  - Maps / Preserve game shader definitions and custom material textures when rebuilding map effects.
  - Viewer / Switching scene actors preserves their selected form and scale without reloading the model.
  - VFX Studio / Opened Inspector sections collapsed and added a Collapse all button to its header.
  - Viewer / Shared a stable gizmo overlay across both viewports so changing actors redraws its axes immediately.
  - Viewer / Kept transform gizmo axes readable at the selected model depth and cleared stale drags when changing actors.
  - Viewer / Fixed incorrect glow, iridescence, and material colors when switching champion forms.
  - VFX Studio / Fixed incorrect textures when switching champion forms, including Ahri Hall of Legends.
  - Chroma Library / Fixed chromas loading an unrelated skin model and made scene names identify the selected chroma.
  - VFX Studio / Exiting a project now clears its active MAP runtime and released backdrop GPU resources before returning to the normal Viewer.
  - Viewer / MAP scenes now resolve shared SKN indices, hash-only Animation Clips, and truncated or collision-renamed BIN dependencies directly from the extracted container so structures and clip VFX are not dropped.
  - VFX Studio / Fixed unresolved child identifiers incorrectly synthesizing or falling back to effect keys from unrelated hashes or names.
  - VFX Studio / Fixed null primitive defaults and invalid curve key pairs to match League VFX parsing semantics.
  - VFX Studio / Matched birth probability tables by using one shared random chance across every populated value channel.
  - VFX Studio / Preserved authored VFX color channels outside the display range until shader and blend evaluation instead of clamping them during curve sampling.
  - VFX Studio / Corrected LegacySimple birth rotation to use its authored Z axis and whole-degree wrapped particle spin.
  - VFX Studio / Synchronized trail and beam emitter UV scrolling to the source playback clock so child ribbons no longer drift from other primitives.
  - VFX Studio / Matched spawn placement with emission-only trail distance tracking, exact shape fallbacks, and authored multi-axis rotation order.
  - VFX Studio / Preserved tiny nonzero direction and spawn axes and applied LegacySimple lifetime scale across all three particle axes.
  - VFX Studio / Matched emitter-space integration and force-field spaces, including bind motion, birth-frame offsets, local field orientation, and tiny orbital axes.
  - VFX Studio / Matched variable-step playback and rig-loop replay so playback speed, checkpoints, and loop boundaries no longer alter particle integration timing.
  - VFX Studio / Rig remains visible in the preview toolbar while standalone motion tuning stays disabled for skeleton-driven Animation Clips.
  - VFX Studio / Parametric clip changes no longer invalidate cached animation assets while rebuilding AnimationGraph playback.
  - VFX Studio / Skin selection now loads its model, Systems, and Animation Clips without auto-playing a System or Animation Clip; playback starts only after explicit selection.
  - VFX Studio / Axis camera views now enter Orbit without losing their target or visible scale.
  - VFX Studio / Fixed duplicate and misleading Animation Clip entries by scoping the browser to the active skin's AnimationGraphData, preserving unresolved clip hashes instead of replacing them with shared .anm filenames, keeping authored clip order, and preferring the first idle clip for preview startup.
  - VFX Studio / Fixed child VFX systems losing parent motion or lifecycle state by keeping carried children attached to their source particle, stopping them when the parent dies, preserving unresolved probability slots, and honoring boneToSpawnAt child anchors.
  - VFX Studio / Fixed Animation Clip playback mismatches caused by applying ParticleEventData scale as a global VFX scale, incorrect skin-scale handling on bones/offsets, and authored VFX system transforms being applied more than once.
  - Viewer / Normal model and Chroma loads no longer initialize VFX systems reserved for VFX Studio.
  - 3D Mesh Analyzer / Restored reliable title-bar dragging for the View Differences window.
  - 3D Mesh Analyzer / Mesh Parts panel can be dragged again after the panel redesign.
  - 3D Mesh Analyzer / Fixed a startup crash caused by initializing the OpenGL viewport before its WPF view model finished construction.
  - 3D Mesh Analyzer / View Differences now keeps OLD and NEW rendering from the first frame instead of remaining blank until a resize.
  - 3D Mesh Analyzer / Mesh visibility now keeps added and removed geometry overlays attached to their owning mesh without creating extra scene models.
  - 3D Mesh Analyzer / Auto-Rotate now rotates the complete comparison scene, including diff overlays and combined geometry.
  - Viewer / Hardened resource cleanup so VFX, viewport, panel and shared loader teardown continue independently if one release step fails.
  - VFX Studio / Champion mesh GPU resources are now released when switching skins or leaving the active VFX project.
  - VFX Studio / Loop now stays enabled or disabled when switching between VFX systems.
  - Viewer / Corrected VFX texture wrapping, trails, blending and distortion to improve effect previews.
  - Diff Viewer / Fixed severe 10-minute freeze and horizontal line blowout when viewing minified JavaScript files (e.g. rcp-fe-lol-navigation.js). Replaced quadratic Jsbeautifier and broken fallback with a high-performance linear JavaScript tokenizer/beautifier featuring regex-literal aware string tokenization, bounded line wrapping, and clamped indentation.
  - Hash Guessing Lab / Wired task cancellation into the centralized progress manager, displaying 'Cancelling Task...' with the orange status glow before returning cleanly to Ready.
  - Status Bar / Synchronized live percentage calculations across all progress views using uniform rounding.
  - Themes / Added smooth sweeping glow animation to indeterminate progress bars.
  - Monitor / Mythic Shop now ignores unrelated Jade storefront sections and shows only Mythic Essence rotations with their correct prices.
  - Viewer / Ground logo opacity now affects the rendered logo correctly.
  - Viewer / Map Environment pan now stops cleanly at the ground collision boundary without lateral drift.
  - Viewer / Map Environment zoom now remains continuous at close range without crossing the terrain or losing nearby surfaces.
  - Viewer / Browser Project now clears the file panel when closing the selected project.
  - Hash Guessing Lab / Fixed RST inventory entries retaining packed offsets and prevented legacy GAME-path evidence from promoting values into BIN catalogs.
  - Explorer / Skips hash catalog initialization when no local hash catalogs exist, avoiding an unnecessary loading delay on empty installations.
  - Explorer / Skips per-chunk type probing when no GAME/LCU path catalogs exist, so empty hash installations build WAD trees without opening every asset payload.
  - Explorer / Comparator now recognize encrypted Riot TEX payloads during extension inference, including unresolved hash entries.
  - Fixed transparent VFX layers clipping and flickering against each other when moving the camera.
  - Fixed oversized uniform mesh effects and stretched celebration screens in VFX Studio.
  - Fixed short VFX timelines restarting before the red playhead reached the real end; preview looping now requires the visible gold marker.
  - Viewer VFX Studio / Palette textures now color particles without replacing their authored alpha coverage, fixing opaque colored cards such as `Aatrox_Base_P_Ready`.
  - Viewer VFX Studio / Uniform ground layers now retain circular proportions across their emitters.
  - Viewer / Fixed shared model materials leaking scoped texture effects into unrelated submeshes.
  - Viewer / Close map views no longer disappear behind projection clipping.
  - Viewer now keeps its standard dark background before any model or map is loaded.
  - Viewer / Model, Chroma, and Map Environment loading now stays responsive without cross-thread scene crashes.
  - Viewer / Transparent map textures no longer develop bright borders in generated mipmaps.
  - Viewer / Map textures no longer flicker when viewing large environments from a distance.
  - Explorer / Fixed an issue where navigating away from Local Files in the sidebar could cause an application crash.
  - Monitor / Asset Tracker: the FOUND counter on the CDN Discovery dashboard card now excludes user-removed assets and refreshes immediately after deleting found assets (REMOVE or Clean Found), instead of keeping the stale total until the window was reopened.
  - Viewer / Fixed the Models list layout that was regressed by the file-grid style refactor: model cards now span the full sidebar width in a vertical list with smooth pixel scrolling (restored ModernListBox base style) instead of floating as horizontal wrapped tiles.
  - Comparator / Historical comparison results now re-resolve their hashes when reopened, so assets that were unnamed at comparison time show their real game paths once the hash catalogs are available.
  - Notifications / Fixed notification category classification so Watcher updates, Comparator/PBE status discoveries, and App/Hash updates appear under their respective tabs instead of defaulting to System.
  - Comparator / Fixed export mode labels in results tab to accurately reflect configured protocol settings (Original vs Smart).
  - Explorer / Fixed an issue where selecting specific files in the Grid View would extract or save the entire parent WAD or folder instead of only the selected items.
  - Explorer / Fixed a bug where navigating or selecting a file in the tree would leave stale selections active in the Grid View, incorrectly displaying the floating action bar when returning to the folder.
  - Viewer VFX Studio / Fixed preview startup on GPUs with standard OpenGL vertex attribute limits.
  - Viewer VFX Studio / Restored authored mesh rotations and non-uniform particle dimensions, removing displaced effects and square overlay planes.
  - Viewer VFX Studio / Removed the artificial 8x additive RGB gain so authored spotlight colors and alpha no longer render overexposed.
  - Viewer VFX Studio / Recovered RGB opacity masks from near-opaque compressed alpha channels, removing black particle quads while preserving meaningful transparency.
  - Viewer VFX Studio / Marked AttachedMesh emitters as non-renderable until owner-model binding is available.
  - Viewer VFX Studio / Restored short-lived mesh emitters that must produce their first particle immediately on activation.
  - Viewer VFX Studio / Rebuilt trail segments with authored orientation, longitudinal tiling, sample limits, and cutoff while removing stationary rectangular artifacts.
  - Viewer VFX Studio / Removed white particle squares caused by additive color and multiplier textures overriding authored transparency.
  - Viewer VFX Studio / Preserved authored SCB/SCO vertex-color gradients so mesh walls and ground layers retain their intended tint and vertical transparency fades.
  - Viewer VFX Studio / Restored authored arbitrary-quad diameters so expanding rings reach their matching mesh boundaries before fading.
  - Viewer VFX Studio / Fixed rotated circular particle masks rendering as repeated corner fragments or stretched quads by honoring transparent texture borders and authored erosion defaults.
  - Viewer VFX Studio / Restored radial particle waves by rotating Legacy spawn motion with its authored emission angle and preserving direction-oriented arbitrary-quad planes.
  - Viewer VFX Studio / Fixed emitter visibility checkboxes in the timeline so their full shape remains visible inside compact rows.
  - Viewer VFX Studio / The yellow loop boundary now follows natural particle and child-system completion instead of treating externally triggered particle/emitter linger values as extra playback time.
  - Viewer VFX Studio / Prevented particleColorTexture-only emitters from rendering the opaque white fallback quad, and exposed base, multiplier, and color-lookup texture roles in Emitters Breakdown.
  - Viewer VFX Studio / Corrected ground-layer arbitrary quads authored with a downward-facing basis so their visual orientation faces upward and follows the expected 2D direction.
  - Viewer chromas now use their own skin BIN so every mesh receives the correct variant texture.
  - Viewer camera toolbar now switches reliably between exact front, back, side, top, and bottom views.
  - Viewer now resolves companion theme materials through their exact skin BIN, including textures referenced from external skin folders.
  - Explorer now clears Grid range selection and its anchor before opening a file.
  - VFX Studio now excludes authored-disabled systems and emitters from playback counts and timeline duration.
  - VFX Studio now presents Riot's authored forward direction toward the bottom of the viewport.
  - Viewer now renders Riot models that use submesh-relative vertex indices correctly.
  - Comparator now clears stale Base and Target data when the preferred game client or its directory changes.
  - Comparator now refreshes Quick Select and version metadata whenever the view is reopened after a game update.
  - Comparator Quick Select now shows only the preferred PBE or LIVE environment while preserving MAIN and backup entries.
  - Restored the original height and rounded proportions of the Comparison Results search and filter toolbar.
  - Preserved Comparator selections and path fields when navigating between main views.
  - Restored resolved audio event names in archived comparisons by preserving dependency decompression metadata and supporting legacy Zstd chunks.
  - Comparator / Smart Sync now mirrors the selected sub-directory (e.g. Plugins) into the base backup path, both on automatic pairing and when switching backups via Quick Select.
  - Comparator / Clearing the Target directory now resets the whole sync pair (Base included), so picking a backup afterwards pairs the roots instead of the previous sub-directory.
  - News / Article banner images now fit inside the rounded header panel instead of overflowing its corners.
  - News / Background discovery now notifies every article published after the newest one already seen, with no per-run cap: the seen-state reference date keeps old feed rotation from ever being re-notified, while all genuinely new articles are reported.
  - News / The seen-state cache now stores publish dates alongside article URLs (auto-migrated from the legacy format) and keeps entries synchronized with the current feed so nothing still published can ever be re-notified.
  - News / Marking a news notification as read (or opening it) now marks the article as seen, so it is never notified again even across app restarts; opening an article from the feed does the same.
  - News / Notification hub cards now use a dedicated newspaper icon and show the article's publish time (relative) instead of the generic notification time.
  - News / Feed toolbar refresh and sort buttons now share the app's standard transparent icon style (as used in LogView), grouped side by side with a divider, and the search box is taller (36px, matching the category picker) and more compact (190px).
  - News / Article reader now shows the lead description, a subtle divider, and the article authors (from the article page) next to the publish date.
  - News / Article loading now shows a skeleton card (banner, title and body lines with a soft pulse animation) plus the spinner, instead of a bare mini spinner.
  - News / Feed toolbar now offers content type filtering (All / Articles / Videos) and a newest/oldest sort toggle, combining with the text search for filtered result counts and a dedicated no-results state.
  - Preserved PTCH data overrides in BIN previews and comparisons.
  - Fixed WAD path normalization and BIN name resolution across class, property, entry, and value domains.
  - Viewer maximize mode now spans the viewport across the full main-content width instead of leaving the hidden inspector column reserved.
  - Viewer Studio snapshots no longer capture the zero-sized legacy camera host or upscale the visible viewport framebuffer.
  - Viewer MapGeometry now resolves Jade textures without false missing warnings, filename collisions, or camera-dependent texture tiling artifacts.
  - Viewer MapGeometry now selects loaded maps in the inspector and keeps large scenes inside the visible camera range.
  - Viewer MapGeometry now opens without the studio grid covering the map.
  - VFX Studio now supports close camera zoom while preserving its dedicated framing and reset position.
  - Backup snapshot count and storage metrics now follow the selected LIVE, PBE, or ALL filter.
  - Unique Meta Schema resolutions now move from research into BIN type and field overrides.
  - Verified RST overrides now resolve across string tables immediately and after restarting the app.
  - MAIN game installations remain selectable for cloning but cannot be deleted as backup snapshots.
  - BIN Hash Guessing now rejects self-confirming literals and cross-domain evidence.
  - BIN Hash Guessing now separates review candidates from context-verified overrides and quarantines legacy findings.
  - BIN inventories now include active unresolved Meta Schema types and fields.
  - Viewer VFX Studio / Rebuilt skin BIN dependency loading so inherited and extractor-truncated effects load without omissions or cross-skin matches.
  - Viewer VFX Studio / Fixed texture colors, transparency modes, atlas frames, UV transforms, erosion, reflection, distortion, and soft-particle intersections.
  - Viewer VFX Studio / Fixed global placement, scaling, and AttachedMesh overlays so VFX follow the animated champion without creating a duplicate body.
  - Viewer VFX Studio / Standardized the systems search field with the shared search-box style, restoring the visible white text caret, placeholder, focus state, and clear action.
  - Viewer VFX Studio / Fixed invisible ground-layer effects such as `Locke_Base_E_Dash_Trail_child_splash` by preventing soft-particle depth fading from erasing geometry coincident with the ground.
  - Viewer VFX Studio / Removed the premature empty-frame restart so delayed, low-rate, and event-driven emitters can reach their authored trigger time.
  - Viewer VFX Studio / Synchronized the red playback needle with the yellow finite-duration boundary; particle exhaustion no longer restarts a finite effect before its authored timeline ends.
  - Viewer VFX Studio / Corrected delayed-emitter timeline geometry so each colored bar starts at its yellow emission marker and ends after emission plus residual particle lifetime.
  - Viewer VFX Studio / Corrected authored `Ray` and `Beam` orientation by using their local forward axis and avoiding duplicate 2D rotation, fixing displaced spotlights such as Samira Skin 30 Pentakill.
  - Viewer VFX Studio / Made `Ray` and `Beam` width camera-facing while preserving authored length direction, restoring both broad Samira Pentakill spotlights instead of edge-on or overlapping planes.
  - Viewer VFX Studio / Preserved initial mesh rotation and rotational velocity on all three axes so authored particle spin is reproduced completely.
  - Viewer VFX Studio / Applied authored uniform birth scaling to mesh primitives, preventing celebration props such as Samira's jumbotron screens and body from expanding by unused Y/Z scale channels.
  - Viewer VFX Studio / Respected uniform lifetime scaling so animated mesh confetti retains its complete 3D shape instead of collapsing into colored streaks.
  - Viewer VFX Studio / Applied uniform birth sizing to billboard flashes without overwriting mesh proportions, restoring compact sparkles instead of elongated color stains.
  - Viewer VFX Studio / Extended downward spotlights to their nearby ground intersection so authored impact lights and beams meet without a floating gap.
  - Viewer VFX Studio / Matched Rays to direction-aligned impact meshes so crossing spotlights continue into their authored opposite-side ground lights.
  - Viewer VFX Studio / Fixed Z-scale flattening bug for 3D Mesh Emitters to prevent 0.01f paper-thin mesh scaling.
  - Viewer VFX Studio / Fixed razor-thin 1.5px quad particle scaling in Sett_Base_W_Min_Swipe by correctly evaluating scalar aspect ratio multipliers.
  - Viewer VFX Studio / Fixed UI clipping for SpeedComboBox (0.25x) and top golden LoopBoundaryHandle shadow.
  - Viewer VFX Studio / Fixed Z-index order and hit-testing priority for golden LoopBoundaryHandle to prevent accidental playhead dragging.
  - Viewer VFX Studio / Made golden loop boundary needle interactively draggable with mouse, and corrected IsSingleParticle lifespan detection (e.g. 0.31s for Sett_Base_Q_Swipe_B instead of 5.30s).
  - Viewer VFX Studio / Added golden loop boundary needle with circular handle (matching Riot editor UI design) to visually bound active VFX duration and prevent timeline jumps.
  - Viewer VFX Studio / Preserved authored zero scale axes used by planar mesh effects instead of replacing them with unrelated dimensions.
  - Viewer VFX Studio / Fixed playback for Sett_Base_W_Min_Tar_Center and short target hit impacts with seamless auto-restart looping.
  - Viewer VFX Studio / Fixed playback and rendering for fast impulse hit effects (like Sett_Base_BA_Hit_01) by allowing fallback texture rendering and accurate short-duration timeline calculation.
  - Viewer VFX Studio / Fixed duplicate skin entries in skin selector by filtering strictly for BIN files inside /skins/ folder.
  - Viewer VFX Studio / Fixed sub-UV texture atlas grid scaling (TexDiv) for mesh emitters to eliminate tiled square particle artifacts.
  - Viewer VFX Studio / Fixed stencil mask handling (negative RenderPass) to eliminate black stencil cap box mesh artifacts in particle craters.
  - Viewer VFX Studio / Fixed blend mode handling for additive particle emitters (blendMode 4 & 5) to eliminate black rectangular overlays in ground effects.
  - Viewer VFX Studio / Unified viewport camera controls, panning, smooth interpolation, and zoom modifiers with the 3D Model Viewport.
  - Viewer VFX Studio / Fixed texture masking on particles to eliminate dark rectangular overlays.
  - Viewer VFX Studio / Fixed texture transparency rendering for Alpha Blend (blendMode 0) particles to eliminate black borders, solid background glows, and unhandled texture alpha artifacts.
  - Viewer VFX textures now animate their authored UV movement, rotation, and multiplier transforms throughout particle playback.
  - Viewer VFX systems can now be selected without crashing the playback panel.
  - Viewer VFX now evaluates authored birth curves, trail geometry, UV scrolling, and erosion channels correctly.
  - Removed synthetic BIN path reconstruction, cross-dictionary structural attacks, and unrelated JSON, CSS, JavaScript, text, and executable scans from BIN guessing.
  - BIN guessing now rejects same-file coincidences without a proven structural relationship and automatically purges legacy unverified research records.
  - BIN inventory now classifies nested ObjectLink values as BIN Entries.
  - BIN JSON now keeps fields, types, entries, and hash values isolated so cross-domain collisions cannot produce incorrect names.
  - Game updates now reject corrupt server chunks and repair incorrect trailing file data safely.
  - Extensionless UI atlas assets now export with their correct `.atlas` extension.
  - GAME and LCU hash files now preserve LF line endings when new matches are saved.
  - Version updates now display the completed verification and updating states before advancing or closing.
  - Background update, Asset Tracker, and PBE checks no longer overlap or continue notifying after shutdown.
  - Raw export now correctly saves loose physical files, including local BNK and WPK sound banks.
  - WAD Path GREP no longer runs the numbered shader attack reserved for GAME Basic Suite.
  - Comparison results no longer report renamed assets as removed.
  - Prevented temporary CDN errors from being recorded as permanently missing assets.
  - Fixed selected Explorer and comparison results keeping their NEW, MODIFIED, and REMOVED colors.
  - Fixed archived single-WAD comparisons saving empty snapshots that could not be previewed.
  - Fixed new asset extraction from a single WAD comparison using invalid duplicate WAD paths.
  - Explorer SAVE now applies SMART conversion to complete selected folders independently of asset-extraction preferences.
  - Fixed Comparison Gallery memory growth, recycled thumbnail loading, and SVG previews after closing or filtering results.
  - Fixed archived Zstd chunk previews without requiring auxiliary metadata.
  - Fixed Versions list scrolling when the pointer is over a version entry.
  - Fixed and unified file selection across Explorer trees, grids, and comparison results while preventing cancelled preview errors.
  - Fixed cancelled media previews removing files used by the active preview.
  - Fixed transparent Viewer backgrounds not accepting camera controls outside the model.
  - Fixed Viewer studio settings and environment options not resetting after removing the last model.
  - Fixed the ground plane reappearing after loading a new model when it was disabled.
  - Fixed previews changing unexpectedly when switching files quickly.
  - Fixed individual WAD lookups failing when virtual paths use backslashes.
  - Fixed ModernListView selected and hover state colors to consistently use HoverColor in Hash Guessing Lab results.
  - Fixed progress spinner animation continuing to rotate after search completes.
  - Fixed BIN and RST guessing results displaying fully qualified class names instead of resolved paths.
  - Fixed source WAD files not displaying correct container paths for resolved BIN and RST matches.
  - Fixed BIN unknown inventories showing 64-bit padding and retaining placeholder zero hashes.
  - Fixed LCU embedded paths losing their directory context during guessing.
  - Added working cancellation, accurate indeterminate progress, and safer unknown-hash persistence to Hash Guessing Lab.
  - Fixed guessing suites reintroducing hashes resolved by an earlier phase of the same run.
  - Fixed historical GAME paths with repeated separators and reduced invalid LCU translation guesses.
  - Fixed recycled Explorer rows changing previews, tabs, and pinned files while scrolling.
  - Fixed BIN comparisons falling back to full JSON when files contain empty optional values.
  - Fixed extraction failing on WADs containing extensionless atlas files that share their name with a sibling directory.
  - Fixed duplicate unsupported format preview screens appearing when clearing the search filter.
  - Fixed application crash when opening the Hash Guessing Lab due to a missing button style or duplicate column definitions.
  - Fixed UI freezing (Not Responding) during long hash guessing sessions by executing calculations asynchronously in background threads.
  - Fixed LCU hash guessing executing redundant search operations on non-text binary files.
  - Fixed Cancel button styling in the Hash Guessing window to match the secondary button design.
  - Fixed WAD Grep UI progress freezes on massive LCU WAD files by updating progress periodically inside the chunk loop.
  - Fixed 3D viewer model rendering as completely white when loading models containing custom file extensions.
  - Fixed a texture mismatch issue where models could load incorrect textures (such as Ahri textures on Locke) due to dictionary property ordering.
  - Removed legacy static mesh loader (ScoLoadingService) and its associated file formats (.sco and .scb) to clean up the codebase.
  - Home / Fixed PBE, LIVE and LOCAL card descriptions rendering lower than the rest of the grid because the background watermark inflated the tile layout.
  - Monitor / Mythic Shop now displays portrait and Classic Pass images instead of placeholders.
  - Monitor now creates only the selected tab, preventing API Center cache work from running during Dashboard startup.
  - Monitor / Dashboard now retains its full state (PBE status, Watcher metrics, Tracker data) when switching between Monitor tabs instead of resetting to blank.
  - Monitor / Backups now retains loaded backups in memory when switching tabs, preventing a jarring reload on every tab return.
  - Version Manager now uses the unified 100 ms visual hold between verification and update completion phases.
  - Version downloads now wait for their final progress state before completing verification and update actions.
  - Comparator and Explorer extraction/save now keep their final progress state visible before opening follow-up views.
  - Fixed the first backup run advancing before its final file count was rendered in the status bar.
  - Fixed shared GridView rows rendering diagnostic object type names instead of their authored table columns in VFX Studio.
  - Monitor / Version Manager: Fixed target installation dropdown not updating when switching tabs after creating or cloning a backup.
  - VFX Studio: Fixed billboard particle emitters with opaque RGB masks rendering rectangular background quad artifacts in Alpha and Additive blend modes.
  - Hash Lab: Fixed shader variant guessing to generate low consecutive permutation indices and broaden HLSL path prefixes in Wad Path Grep.
  - Hash Lab: GAME and LCU attacks now stop promptly when Cancel is pressed, including WAD path scanning.
  - Monitor / API Center: Fixed background placeholder icons remaining visible behind transparent reward and store card artwork.
  - Fixed update checks failing with an error when release data is temporarily incomplete.
  - Fixed version verification freezing or running out of memory on corrupted manifests.
  - Fixed audio previews leaving background conversions running after switching files.
  - Fixed 3D Mesh Analyzer displaying empty viewports on opening with seamless Dispatcher render handover and no opacity transitions.
  - Fixed 3D Mesh Analyzer camera controls and viewport rendering freezing after the Silk.NET OpenGL migration by maintaining an active rendering loop.
  - Fixed 3D Mesh Analyzer single-model view incorrectly creating a combined scene and displaying a model badge on the empty viewport side.
  - Fixed 3D Mesh Analyzer Old Viewport badge displaying '2 models' in split mode instead of the loaded model filename.
  - Fixed 3D Mesh Analyzer model highlighting for Silk.NET OpenGL using ColorTint and AlphaCutoff to display green (added), red (removed), and blue (modified) topological differences.
  - WAD Comparison / Unified the 'Ready' progress hold delay to 300ms across all file comparisons (3D meshes, text/data, textures, audio banks, and batch comparisons) for smooth visual transitions.
  - 3D Mesh Analyzer / Updated the viewport container background to use the SidebarBackground theme resource, matching the main Viewer.
  - 3D Mesh Analyzer / Synchronized camera framing to automatically focus and scale to loaded model bounds on open.
  - 3D Mesh Analyzer / Cleaned up legacy WPF material allocations and streamlined topological overlay rendering.
  - Fixed 3D Mesh Analyzer camera reset leaving the Old Version viewport unsynchronized after switching camera views.
  - Viewer / Fixed greenish-blue silhouette edges on champion skins by resolving extracted WAD mask textures and honoring authored coverage.
  - Viewer / Supported procedural glass materials with transparency and fresnel highlights, preventing opaque white surfaces on untextured glass submeshes.
  - Viewer / Expanded authored SKN material effects with independent distortion, layered masks, transitions, emission, flow and vertex deformation without dropping existing material behavior.
  - VFX Studio / Aligned particle emission, integration, curve sampling, linger rotation and global particle pool behavior.
  - VFX Studio / Aligned skin animation idle effects with deterministic seeds and missing-bone attachment offsets.
  - VFX Studio / Aligned child-system pool budgets, lifecycle timing, deterministic lineage and checkpoint restoration.
  - VFX Studio / Aligned linked BIN resolver scope, named asset lookup and mesh fallback resolution.
  - VFX Studio / Aligned shader premultiplication, texture filtering and distortion fallbacks.
  - VFX Studio / Aligned mesh and texture resource failures and VFX mesh tinting.
  - VFX Studio / Aligned rig clocks, animation pose looping, bone anchors, hierarchy and world-space transforms.
  - VFX Studio / Improved playback transport, rig tuning, deterministic seeds and per-system run state.
  - Viewer / Fixed opaque SKN color-map alpha creating transparent holes in champion models.
  - VFX Studio / Fixed loading crashes for particle lifetimes using single-value probability tables.
  - Viewer / Fixed authored SKN face culling so champion materials render their outward-facing geometry.
	- Map shader preview now preserves authored pass texture bindings and correct terrain fallback lighting.
