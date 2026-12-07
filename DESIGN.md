# Uninstaller: UI Design

**Approach:** Same layout and workflow as IObit Uninstaller, with our own name, logo, colors and icons. Do not copy IObit's logo, icons, name, graphics or exact color scheme.

**App name:** TBD (placeholder: `MyUninstaller`)

**UI polish rule:** Use the `unslop` skill (`/unslop`) whenever building or changing any UI screen, so the app doesn't look AI-generated (no purple gradients, glows, gradient text, emoji labels, uneven spacing, etc.). Run it on each screen before calling the screen done.

## Direction (from the unslop pass)

- **Product:** A Windows uninstaller that removes programs and what they leave behind, with no ads
- **Character:** exact, quiet, trustworthy
- **World:** disk space and the registry: graphite neutrals, one teal accent
- **Moment:** the "space to free" figure in the action bar and the Done summary (teal, mono)
- **Signature:** a thin footprint bar under each program's size, showing its size relative to the largest program. Use it only for sizes.
- **Rules:** surfaces stay neutral; teal only for the primary action, checked state, focus and the space figure; figures in Cascadia Mono; no emoji, no gradients, no glows

---

## 1. Main window layout

```
┌─────────────────────────────────────────────────────────────┐
│  [Logo] MyUninstaller                 🔍 Search...   ⚙  ─ □ ✕│
├──────────────────┬──────────────────────────────────────────┤
│ ▸ All Programs   │ ☐  Name              Size    Date     🗑  │
│   Recently Inst. │ ☐  [ico] Chrome      512 MB  2026-11  🗑  │
│   Large Programs │ ☐  [ico] VS Code     380 MB  2026-10  🗑  │
│   Rarely Used    │ ☐  [ico] VLC         120 MB  2026-08  🗑  │
│   Windows Apps   │ ☐  [ico] 7-Zip         5 MB  2026-05  🗑  │
│ ──────────────── │  ...                                     │
│   Browser Ext.   │                                          │
│   Startup        │                                          │
│   Install Monitor│                                          │
│   History        ├──────────────────────────────────────────┤
│                  │ 2 selected · 892 MB        [ Uninstall ] │
└──────────────────┴──────────────────────────────────────────┘
```

- **Default size:** 1180 × 740, minimum 900 × 560
- **Window chrome:** Custom title bar (`WindowChrome`) with the logo, app name, search box, settings button and window controls
- **Three regions:** Sidebar (fixed 240 px), content area (program list), action bar (bottom, 64 px)

## 2. Sidebar

| Item | Shows |
|---|---|
| All Programs | Every installed desktop program |
| Recently Installed | Installed in the last 7 days |
| Large Programs | Larger than 100 MB |
| Rarely Used | Not used for 60+ days |
| Windows Apps | Store / UWP apps and built-in apps |
| — divider — | |
| Broken Entries | Programs whose uninstaller file is missing |
| — divider — | |
| Startup | Programs that start with Windows |
| Browser Extensions | Chrome, Edge, Brave, Firefox extensions |
| Install Monitor | Tracked installs |
| History | Uninstall log |

- The tool pages (below the second divider) have no count badge and hide the search box, column headers and action bar. Each has its own header: title, a short one-line explanation in muted text, and a refresh button where it makes sense.

- Each item has an icon, a label and a count badge (e.g. `All Programs  142`)
- The selected item has an accent bar on the left and a highlighted background

## 3. Program list

**Columns:** Checkbox · Icon + Name (with publisher in smaller text below) · Size · Install date · Version · Uninstall button (🗑)

- Click a column header to sort
- Hovering a row highlights it and shows the 🗑 button clearly
- Double-click a row to open the details panel
- Selecting rows updates the action bar ("2 selected · 892 MB")
- Header checkbox selects / deselects all visible rows

**Right-click menu:**
- Uninstall
- Force uninstall
- Open install folder
- Open in Registry Editor
- Search on Google
- Copy name

## 4. Action bar (bottom)

- Left: selection summary (`3 selected · 1.2 GB`)
- Right: primary **Uninstall** button (accent color, disabled when nothing is selected)
- Optional checkbox: "Create a restore point before uninstalling"

## 5. Uninstall flow (dialogs)

**Step 1: Confirm**
```
┌──────────────────────────────────────────┐
│  Uninstall 2 programs?                   │
│                                          │
│  [ico] Chrome          512 MB            │
│  [ico] VLC             120 MB            │
│                                          │
│  ☑ Create a restore point                │
│  ☑ Remove leftovers automatically        │
│                                          │
│                  [ Cancel ] [ Uninstall ]│
└──────────────────────────────────────────┘
```

**Step 2: Progress:** Progress bar with the current program name and status ("Running uninstaller...", "Scanning leftovers...")

**Step 3: Leftovers** (dialog widens to 640)
```
┌──────────────────────────────────────────────────────────────┐
│  6 leftovers found                                           │
│  Files go to the Recycle Bin. Registry keys are backed up    │
│  before they are deleted.                                    │
│ ──────────────────────────────────────────────────────────── │
│  Files and folders · 4                                       │
│  ☑ [folder] C:\Users\...\AppData\Local\Programs\Zentrix 195 KB│
│  ☑ [folder] Start Menu\Zentrix Notes                    1 KB │
│  Registry keys · 2                                           │
│  ☑ [key]    HKCU\Software\Zentrix Labs\Zentrix Notes         │
│ ──────────────────────────────────────────────────────────── │
│  6 selected · 245 KB        [ Keep all ] [ Delete selected ] │
└──────────────────────────────────────────────────────────────┘
```
- Every item starts checked; each row has a tooltip with the full path and the program it came from
- Paths in mono; Start Menu, Desktop, HKCU and HKLM prefixes are shortened
- The selection figure is the screen's teal "moment"

**Step 4: Done:** Summary ("Zentrix Notes removed", "260 KB freed" in teal mono), the result list with a status dot per program (green removed, grey still installed / skipped, red failed), any leftovers that could not be removed with the reason, and an "Open registry backup" button when keys were backed up.

**Confirm dialog options:** "Scan for leftovers afterwards" (on by default) and "Create a restore point first" (off by default, disabled when not running as administrator).

**Keyboard:** Esc closes the dialog on the Confirm and Done steps only, never while something is running or while leftovers wait for a decision.

## 5b. Tool pages (Phase 4)

All tool pages reuse the program list's 56 px rows, 32 px icons with a raised placeholder, mono figures and hover-only row actions.

**Startup**
- Columns: Icon + Name (publisher below) · Starts from ("Registry · this user", "Startup folder · all users") · reveal-in-Explorer button on hover · On switch
- Switch: 36 × 20 track, accent fill when on. All-users items are disabled (40 % opacity, tooltip) without admin rights
- A turned-off item's name drops to secondary text color. A missing target shows "File not found" in the warning color
- The header count reads `6 of 7 on`

**Browser extensions**
- Columns: Icon (extension's own PNG, puzzle glyph fallback) + Name (`Browser · Profile · Theme · Turned off` below) · Version (mono) · **Manage** secondary button
- No remove button: Manage opens the extension's own page in its browser

**Install monitor**
- Idle: a card "Watch a new install" with **Start watching**, then "Recorded installs" (name, item count, date, forget button on hover)
- Watching: the same card with a green dot, "Run an installer" on the left, Cancel and **Finish** on the right
- Result: title `<Program> added 8 items`, an editable program name field, the found items as a checkbox list (same line style as the leftovers dialog), Discard and **Save**

**History**
- The moment: total space freed in large mono accent type (40 px), "freed by N uninstalls since <date>" below
- Columns: When (mono) · Program (publisher · leftovers below) · Result (status dot + text) · Freed (mono, right-aligned)
- Clear history is two clicks: the first turns the button into "Click again to clear" in the danger color for 4 seconds

**Settings**
- Reached from the bottom of the sidebar, above the admin status, apart from the pages
- One left-aligned column, at most 760 px wide, scrolling. Sections (15 px medium title, optional muted hint) hold rows on one card (radius 12) split by hairlines
- A row is label + muted hint on the left, the control on the right, at least 64 px tall
- Choices among a few values use a segmented control: raised track, radius 8, the chosen segment a background-colored step with a strong hairline. Figures in segments (`7 days`, `100 MB`) are mono
- On/off rows reuse the startup switch. Every change saves immediately, there is no Save button
- Delete all backups is two clicks, like Clear history

## 6. Colors

Two themes, following the Windows theme automatically (user can override in Settings).

| Token | Dark | Light |
|---|---|---|
| Sidebar | `#0F0F10` | `#F4F4F5` |
| Background | `#141415` | `#FAFAFA` |
| Card (dialogs, menus) | `#19191B` | `#FFFFFF` |
| Raised (inputs, active nav) | `#232325` | `#EDEDEF` |
| Row hover | `#1D1D20` | `#F1F1F2` |
| Hairline | text at 8% | text at 8% |
| Text primary | `#EDEDED` | `#171717` |
| Text secondary | `#A1A1A6` | `#525252` |
| Text muted | `#85858B` | `#6E6E6E` |
| Accent | `#2BB3A3` (teal, dark text on it) | `#13786D` (white text on it) |
| Accent hover | `#35C7B6` | `#0F665D` |
| Selected row | accent at 15% | accent at 10% |
| Danger | `#E5484D` | `#DC2626` |
| Positive | `#4CC38A` | `#16A34A` |
| Warning | `#E3A93B` | `#B7801A` |

- Accent is used for the primary button, selected sidebar item, checkboxes and progress bars
- Danger is used only for force uninstall and delete confirmations

## 7. Typography

- **Font:** Segoe UI Variable (fallback: Segoe UI)
- **Sizes:**
  - Window title / dialog title: 18 px, SemiBold
  - Section header: 14 px, SemiBold
  - Body / list rows: 14 px, Regular
  - Figures (size, date, version, counts): Cascadia Mono, 12 to 14 px
  - Secondary text (publisher, paths): 12 px, Regular, muted color

## 8. Icons

- **UI icons:** Segoe Fluent Icons (built into Windows 11) with Segoe MDL2 Assets as the fallback on Windows 10
- **Program icons:** Extracted from each program's `DisplayIcon` / executable, cached in memory, with a generic app icon fallback
- **App logo:** Our own design (to be created)
- The emoji in the mockups above (🔍 🗑 📁 🔑 ⚙) are placeholders only. Use Segoe Fluent Icons in the real UI, never emoji.

## 9. Spacing and shape

- Spacing scale: 4, 8, 12, 16, 24, 32 px (everything on the 4 px grid)
- Corner radius: 4 px (checkboxes), 8 px (buttons, inputs, rows, nav items), 10 px (menus), 12 px (dialogs)
- List row height: 56 px, 2 px gap
- Sidebar item height: 36 px
- Subtle shadows only on dialogs and popups

## 10. Motion

- Hover and selection transitions: 120 ms
- Dialog open: fade + slight scale, 150 ms
- No animations that block input or delay showing the list

## 11. WPF implementation notes

- **Pattern:** MVVM with `CommunityToolkit.Mvvm`
- **Theming:** Colors as `ResourceDictionary` files (`Themes/Dark.xaml`, `Themes/Light.xaml`) swapped at runtime; components use `DynamicResource`
- **List:** `ListView` / `DataGrid` with `VirtualizingStackPanel.IsVirtualizing="True"` and `VirtualizationMode="Recycling"`
- **Search:** Filter through `ICollectionView` with a short debounce (~150 ms)
- **Icons:** Loaded asynchronously after the list is shown, then cached
- **Dialogs:** In-window overlay dialogs (not separate OS windows) to keep the app feeling fast
- **Admin rights:** `app.manifest` with `requestedExecutionLevel="requireAdministrator"`

## 12. Screens to build (in order)

1. Main window: sidebar + program list + action bar
2. Uninstall confirm dialog
3. Progress view
4. Leftovers dialog
5. Done summary
6. Settings (theme, uninstall defaults, list filters, app data) · done. Language was dropped: the app is English only for now
7. Remaining sidebar pages (Browser Extensions, Startup, Install Monitor, History) · done
