namespace Bemo
open System
open System.Drawing
open System.Runtime.InteropServices
open System.Windows.Forms
open Bemo.Win32

/// A window the tab search can switch to.
type TabSearchEntry = {
    hwnd:IntPtr
    /// The tab's name: the user's rename, else the window title.
    title:string
    /// Translated command and setting names, kept separate from descriptions.
    names:string list
    /// The process's file name without .exe.
    program:string
    /// Both names and the program, indexed with SearchText.key.
    keywords:string list
    /// Its shortcut, in lower case as "ctrl+alt+t": matched only by a search that starts as a
    /// key does, so "al" for Align tabs does not list every key with Alt.
    keys:string list
    /// Tabs of one group share a number; groups are numbered from the most recently used.
    group:int
    /// 0 for the most recently used tab, the active tab last.
    recency:int
    /// The virtual desktop the window is on when that is not the one in view, else "".
    desktop:string }

/// The search box's rows, in logical pixels: room for a line of text and a small app icon,
/// eleven of them about as tall as nine of the earlier, roomier rows.
module TabSearchMetrics =
    let rowHeight = 36
    let iconSize = 20
    let visibleRows = 11

module TabSearch =
    /// Keep the earliest position of the strongest match, rather than an earlier weak occurrence.
    let private termMatch (term:string) (text:string) =
        let rec find start firstInside =
            match text.IndexOf(term,start,StringComparison.Ordinal) with
            | -1 -> firstInside |> Option.map(fun at -> 1,at)
            | at when at=0 || not (Char.IsLetterOrDigit text.[at-1]) -> Some(2,at)
            | at -> find (at+1) (firstInside |> Option.orElse (Some at))
        find 0 None

    /// 2 at the start of a word, 1 elsewhere, 0 not at all.
    let quality term text = termMatch term text |> Option.map fst |> Option.defaultValue 0

    /// A shortcut such as "ctrl+]" must keep its punctuation.
    let private compact (query:string) =
        if query |> Seq.exists(fun c -> not (Char.IsLetterOrDigit c || Char.IsWhiteSpace c)) then ""
        else String(query.ToLowerInvariant() |> Seq.filter Char.IsLetterOrDigit |> Array.ofSeq)

    let private boundary (text:string) i = i=0 || not (Char.IsLetterOrDigit text.[i-1])

    let rec private nextLetter initials (text:string) i =
        if i=text.Length || (Char.IsLetterOrDigit text.[i] && (not initials || boundary text i)) then i
        else nextLetter initials text (i+1)

    /// Scan indexed keywords in place. A joined word beats initials even when it comes
    /// later. Keep just the starting offset and mode until a visible row needs highlights.
    let private looseMatch (typed:string) (text:string) =
        if typed.Length<2 || typed.Length>text.Length then None
        else
            let rec matches initials pos k =
                if k=typed.Length then true
                else
                    let i = nextLetter initials text pos
                    if i=text.Length || text.[i]<>typed.[k] then false
                    else matches initials (i+1) (k+1)
            let rec scan start firstInitials =
                let at = text.IndexOf(typed.[0],start)
                if at<0 then firstInitials
                elif not (boundary text at) then scan (at+1) firstInitials
                elif matches false (at+1) 1 then Some(at,false)
                elif Option.isNone firstInitials && matches true (at+1) 1 then scan (at+1) (Some(at,true))
                else scan (at+1) firstInitials
            scan 0 None

    /// A search that starts as a shortcut does: a modifier's name or a function key, as "ctrl+",
    /// "alt t" or "f5". Only such a search looks at the rows' keys.
    let looksLikeKey (query:string) =
        let typed = query.TrimStart().ToLowerInvariant()
        ["ctrl";"alt";"shift";"win"] |> List.exists(fun name -> typed.StartsWith name)
        || (typed.Length>=2 && typed.[0]='f' && Char.IsDigit typed.[1])

    type private Query = { terms:string[]; phrase:string; joined:string; keyed:bool }

    let private prepare text =
        let query = SearchText.fold text
        let words = query.Split([|' ';'\t'|],StringSplitOptions.RemoveEmptyEntries)
        { terms=Array.map (fun (word:string) -> word.ToLowerInvariant()) words
          phrase=String.Join(" ",words); joined=compact query; keyed=looksLikeKey query }

    let private strongest term words =
        let rec scan best rest =
            match rest with
            | [] -> best
            | text::tail ->
                match best,termMatch term text with
                | _,None -> scan best tail
                | _,Some(2,0) -> Some(2,0)
                | Some(q,p),Some(quality,at) when q>quality || (q=quality && p<=at) -> scan best tail
                | _,hit -> scan hit tail
        scan None words

    /// None when a term is missing; otherwise higher for better matches, with how many terms only
    /// the row's hidden words hold, not its name, app or key. Terms are separated by spaces and may
    /// come in any order; case is ignored.
    let private wordRank (query:Query) (entry:TabSearchEntry) =
        let title = SearchText.key entry.title
        let keyed = query.keyed
        let words = if keyed then entry.keywords @ entry.keys else entry.keywords
        let shown = title :: SearchText.key entry.program :: (if keyed then entry.keys |> List.map(fun key -> key.ToLowerInvariant()) else [])
        query.terms
        |> Array.fold (fun total term ->
            total |> Option.bind(fun (sum,position,hidden) ->
                let best = strongest term words
                // Where it stands in the name, when the name has it as well as any: a keyword that
                // has it sooner does not put a row above one named alike.
                let best =
                    match best,termMatch term title with
                    | Some(quality,_),Some(inName,at) when inName=quality -> Some(quality,at)
                    | _ -> best
                let unseen = if shown |> List.exists(fun text -> (termMatch term text).IsSome) then 0 else 1
                best |> Option.map(fun (quality,at) -> sum+quality,position+at,hidden+unseen))) (Some(0,0,0))

    /// As wordRank, or, when the words are not there, typed without spaces or as initials: such a
    /// row comes after every row with the words, the name before the other keywords.
    let private rank (query:Query) (entry:TabSearchEntry) =
        match wordRank query entry with
        | Some found -> Some found
        | None when query.joined.Length<2 -> None
        | None ->
            match looseMatch query.joined (SearchText.key entry.title) with
            | Some(at,_) -> Some(0,at,0)
            | None ->
                entry.keywords |> List.tryPick (looseMatch query.joined)
                |> Option.map(fun (at,_) -> 0,1000+at,1)

    let score query entry = rank (prepare query) entry |> Option.map(fun (quality,_,_) -> quality)

    let matches query entry = (score query entry).IsSome

    /// 0 for a row named just what was typed, 1 for one whose name starts with it, 2 for one whose
    /// name or app has it as typed from the start of a word: the whole name of a command finds that
    /// command before a longer one, or a description, that mentions it, and "next t" finds
    /// "Switch to next tab" before "Focus the next pane".
    let private named (query:Query) (entry:TabSearchEntry) =
        let typed = query.phrase
        let phrase (text:string) = termMatch (typed.ToLowerInvariant()) (text.ToLowerInvariant()) |> Option.exists(fun (quality,_) -> quality=2)
        let names = entry.title :: entry.names |> List.map SearchText.fold
        let terms = query.terms
        if typed="" then 3
        elif names |> List.exists(fun name -> name.Equals(typed,StringComparison.CurrentCultureIgnoreCase)) then 0
        elif names |> List.exists(fun name -> name.StartsWith(typed,StringComparison.CurrentCultureIgnoreCase)) then 1
        elif names |> List.exists phrase || phrase (SearchText.fold entry.program) then 2
        elif entry.names.IsEmpty || names |> List.exists(fun name -> terms |> Array.forall(fun term -> (termMatch term (name.ToLowerInvariant())).IsSome)) then 3
        else 4

    /// How well an entry matches, best first: its name, match quality, terms its name shows, earlier
    /// positions, a window on the desktop in view, then recency. None when it does not match.
    let private priority query (entry:TabSearchEntry) =
        rank query entry |> Option.map(fun (quality,position,hidden) -> named query entry,-quality,hidden,position,(if entry.desktop="" then 0 else 1),entry.recency)

    let order query = priority (prepare query)

    /// The best match. With nothing typed that is the previous tab, so Enter goes back to it as
    /// Alt+Tab does.
    let best query (entries:TabSearchEntry list) =
        let key = order query
        entries
        |> List.choose(fun entry -> key entry |> Option.map(fun value -> entry,value))
        |> function [] -> None | rows -> Some(fst (List.minBy snd rows))

    /// The matching entries to list: in their groups while nothing is typed, else best match first.
    let ranked query (entries:('a * TabSearchEntry) list) =
        let key = order query
        let matching = entries |> List.choose(fun row -> key (snd row) |> Option.map(fun value -> row,value))
        if String.IsNullOrWhiteSpace query then matching else matching |> List.sortBy snd

    let shown query entries = ranked query entries |> List.map fst

    /// Ctrl+Backspace: the text with the word before the caret gone, and the caret where it began;
    /// a selection goes instead. A plain text box put a box character in its place.
    let deleteWordBefore (text:string) (caret:int) (selected:int) =
        if selected>0 then text.Remove(caret,selected),caret
        else
            let mutable start = caret
            while start>0 && Char.IsWhiteSpace text.[start-1] do start <- start-1
            while start>0 && not (Char.IsWhiteSpace text.[start-1]) do start <- start-1
            text.Remove(start,caret-start),start

    /// The program, and the desktop of a window on another one.
    let source (entry:TabSearchEntry) =
        match entry.program,entry.desktop with
        | program,"" -> program
        | "",desktop -> desktop
        | program,desktop -> program+" · "+desktop

    /// Where the typed terms appear in a text, as (start,length) runs to highlight. The terms
    /// typed as one phrase light up as one where the text has them so, space and all.
    let highlights (query:string) (original:string) =
        let query,text = SearchText.fold query,SearchText.fold original
        let terms = query.Split([|' ';'\t'|],StringSplitOptions.RemoveEmptyEntries) |> List.ofArray
        let phrase = String.Join(" ",terms)
        let found =
            (if terms.Length>1 then phrase::terms else terms)
            |> Seq.collect(fun term ->
                Seq.unfold(fun start ->
                    match text.IndexOf(term,start,StringComparison.OrdinalIgnoreCase) with
                    | -1 -> None
                    | at -> Some((at,at+term.Length),at+1)) 0)
            |> Seq.sort |> List.ofSeq
        // Typed without spaces or as initials: the letters it took, each run of them lit up.
        let found =
            if not found.IsEmpty then found
            else
                let typed,lower = compact query,text.ToLowerInvariant()
                match looseMatch typed lower with
                | None -> []
                | Some(start,initials) ->
                    let mutable pos = start
                    [ for _ in typed do
                        let at = nextLetter initials lower pos
                        pos <- at+1
                        yield at,pos ]
        // Overlapping and adjacent runs merge, as with "ab" and "bc" in "abc".
        found
        |> List.fold(fun runs (start,stop) ->
            match runs with
            | (lastStart,lastStop)::rest when start<=lastStop -> (lastStart,max lastStop stop)::rest
            | _ -> (start,stop)::runs) []
        |> List.rev
        |> List.map(fun (start,stop) ->
            let range = start,stop-start
            if text.Length=original.Length then range else SearchText.originalRange original range)

    /// The wheel shows the file name, so a shared parent folder should not select every tab.
    let wheelEntry renamed (entry:TabSearchEntry) =
        let title = renamed |> Option.defaultWith(fun () -> WindowTitle.tabName entry.title)
        { entry with title=title; keywords=[SearchText.key title; SearchText.key entry.program] }

    let switcherResults (entries:TabSearchEntry list) =
        let rows = entries |> List.map(fun entry -> TaskWindowItem(entry.hwnd,None),{entry with keywords=SearchText.key (TaskWindowDisplay.name entry.hwnd)::entry.keywords})
        fun query -> shown query rows |> List.map(fun (window,entry) ->
            { window=window; title=entry.title; highlights=highlights query entry.title })

    let create hwnd title original program =
        { hwnd=hwnd; title=title; names=[]; program=program
          keywords=[title;original;program] |> List.filter((<>) "") |> List.distinct |> List.map SearchText.key
          keys=[]; group=0; recency=0; desktop="" }

    /// Where a window on another virtual desktop is: the name the user gave that desktop, or its
    /// number.
    let desktopOf (window:Window) =
        if not (WindowCloaking.IsCloakedByShell window.hwnd) then ""
        else
            match VirtualDesktop.desktopId window.hwnd |> Option.map VirtualDesktop.describe with
            | Some(_,Some name) -> name
            | Some(Some place,None) -> tr (Strings.TabSearch.desktop place)
            | _ -> tr Strings.TabSearch.otherDesktop

    let private entryFrom (nameOverride:IntPtr -> string option) (window:Window) text className =
        // Store apps all run in ApplicationFrameHost, which tells them apart no better than nothing.
        let program =
            if className="ApplicationFrameWindow" then ""
            else try IO.Path.GetFileNameWithoutExtension(window.pid.exeName) with _ -> ""
        { create window.hwnd (nameOverride window.hwnd |> Option.defaultValue text) text program with desktop=desktopOf window }

    let entry nameOverride (window:Window) = entryFrom nameOverride window window.text window.className

    /// Lists groups one after another, the most recently used first, each in its tab order.
    /// zorder gives each window's place in the z-order, 0 at the top.
    let arrange (zorder:IntPtr -> int) (active:IntPtr) (groups:TabSearchEntry list list) =
        // Group membership can overlap while a window transfers between group threads.
        let seen = Collections.Generic.HashSet<IntPtr>()
        let groups = groups |> List.map(List.filter(fun entry -> seen.Add entry.hwnd))
        let used (entry:TabSearchEntry) = if entry.hwnd=active then Int32.MaxValue else zorder entry.hwnd
        let recency =
            groups |> List.concat |> List.sortBy used |> List.mapi(fun index entry -> entry.hwnd,index) |> Map.ofList
        let listed =
            groups
            |> List.filter(List.isEmpty >> not)
            |> List.sortBy(fun tabs -> tabs |> List.map(fun entry -> zorder entry.hwnd) |> List.min)
            |> List.mapi(fun group tabs -> tabs |> List.map(fun entry -> { entry with group=group; recency=recency.[entry.hwnd] }))
            |> List.concat
        // The window in front last: it is where the search was opened from, seldom where it is
        // going, and the first row is then the one Enter switches to. Still listed, to be found
        // by name and given a key.
        let current,others = listed |> List.partition(fun entry -> entry.hwnd=active)
        others @ current

    let groupTabs nameOverride active members =
        let os = OS()
        let depths = os.windowZorders
        let tabs =
            members |> List.choose(fun hwnd ->
                if not (WinUserApi.IsWindow hwnd) then None
                else
                    let row = entry nameOverride (os.windowFromHwnd hwnd)
                    Some(if String.IsNullOrWhiteSpace row.title then {row with title=row.program} else row))
        arrange (fun hwnd -> depths.tryFind(hwnd).def(Int32.MaxValue)) active [tabs]

    /// Every group's tabs and switchable windows without tabs, each listed once.
    let tabs nameOverride (active:IntPtr) (groups:IntPtr list list) =
        let os = OS()
        let handles = Win32Helper.GetWindowsInZOrder()
        let zorder = WindowOrder.ranks handles
        let grouped = Collections.Generic.HashSet<IntPtr>()
        let read isMember hwnd =
            let window = os.windowFromHwnd hwnd
            if not isMember && not window.isAltTabWindow then None else
            let text = window.text
            if String.IsNullOrEmpty text || (not isMember && text="Microsoft Text Input Application") then None else
            let className = window.className
            if not isMember && className="Windows.UI.Core.CoreWindow" then None
            else Some(entryFrom nameOverride window text className)
        // A transfer can list the same tab twice. Read its title and process only once.
        let members = groups |> List.map (List.choose(fun hwnd -> if grouped.Add hwnd then read true hwnd else None))
        let ungrouped =
            [ for hwnd in handles do
                if not (grouped.Contains hwnd || TaskbarProxies.contains hwnd) then
                    match read false hwnd with Some row -> yield [row] | None -> () ]
        arrange (fun hwnd -> zorder.tryFind(hwnd).def(Int32.MaxValue)) active (members @ ungrouped)

/// A leading hash temporarily searches across groups. Other hashes remain literal title text.
module TagSearch =
    type Query = Ordinary | Browse of string | Filter of Set<string> * string

    let parse state (text:string) =
        let rec read ids (rest:string) =
            if not(rest.StartsWith("#",StringComparison.Ordinal)) then
                if Set.isEmpty ids then Ordinary else Filter(ids,rest)
            else
                let value = rest.Substring(1)
                let quoted = value.StartsWith("\"",StringComparison.Ordinal)
                let value = if quoted then value.Substring(1) else value
                let stop = if quoted then value.IndexOf('"') else value.IndexOfAny([|' ';'\t'|])
                let word = if stop<0 then value else value.Substring(0,stop)
                match WindowTags.byName word state with
                | Some tag when not quoted || stop>=0 ->
                    let tail = if stop<0 then "" else value.Substring(stop+1).TrimStart()
                    read (Set.add tag.tagId ids) tail
                | _ when ids.IsEmpty -> Browse word
                | _ -> Filter(ids,rest)
        read Set.empty (text.TrimStart())

/// In the tag browser the search box contains only what the user typed.
type private TagScope = WindowSearch | TagNames | WithinTag of string

/// Look up the selected tag by ID again after a live edit.
type TagEditorPage = {
    listTags:unit -> (string * CommandChoice) list
    createTag:CommandChoice
    deleteTag:string -> unit
    properties:string -> (string * CommandChoice list) option
    members:string -> bool -> CommandChoice list
    removeMember:string -> IntPtr -> unit }

type private TagSection = Overview | Properties of string | Members of id:string * swatch:Color option

/// Read rules and window titles once per search, never on each keystroke.
type WindowTagSearch(state:WindowTagState, entries:TabSearchEntry list) =
    let assigned =
        if state.tags.IsEmpty then Map.empty else
        entries |> List.map(fun entry -> entry.hwnd,WindowTags.onWindow state entry.hwnd) |> Map.ofList
    let byTag =
        entries |> List.collect(fun entry ->
            assigned.TryFind entry.hwnd |> Option.defaultValue []
            |> List.map(fun tag -> tag.tagId,entry))
        |> List.groupBy fst |> List.map(fun (id,rows) -> id,List.map snd rows) |> Map.ofList
    member _.Parse text = TagSearch.parse state text
    member _.Names ids =
        state.tags |> List.choose(fun tag -> if Set.contains tag.tagId ids then Some tag.tagName else None)
    member _.On hwnd = assigned.TryFind hwnd |> Option.defaultValue []
    member _.Entries =
        state.tags |> List.mapi(fun i tag ->
            let members = byTag.TryFind tag.tagId |> Option.defaultValue []
            let entry = TabSearch.create (IntPtr(-1-i)) (WindowTags.label tag) tag.tagName ""
            {entry with recency=i},tag.tintColor,members)

/// How a row's shortcut is set from the palette: the one it has now; what holds a key already,
/// by name, if anything; and setting one, false when another program holds the key.
/// A row's shortcut: the key it has, what has a key besides it, and setting one. inList: a key
/// of the lists, used only in these boxes, which Tab may be.
type ShortcutAssignment = { current:int; usedBy:int -> ShortcutHolder option; set:int -> bool; inList:bool }

module ShortcutAssignment =
    let forKey key =
        { current=Services.program.getHotKey key
          usedBy=Commands.anyHolderOf key
          set=Services.program.setHotKey key
          inList=false }

/// A page of the palette beside the windows: what it lists, with a glyph for its rows, and what
/// choosing a row does. Its entries carry a number of their own in place of a window handle.
type PalettePage = {
    scope:PaletteScope
    /// On the line under the box, where Tab brings it.
    caption:string
    /// The hint in the empty box.
    prompt:string
    /// Said when what is typed matches nothing.
    noMatches:string
    /// Said when the page has nothing to list, nothing typed, such as before any workspace is saved.
    noEntries:string
    glyph:TreeListGlyph
    /// Windows whose app icons show before the row's name, side by side; empty to use `glyph`.
    icons:TabSearchEntry -> IntPtr list
    entries:TabSearchEntry list
    choose:TabSearchEntry -> CommandOutcome
    /// For a row that can be given a shortcut with Alt+Enter.
    shortcut:TabSearchEntry -> ShortcutAssignment option
    invalidateShortcuts:unit -> unit
    /// A row listed in the muted colour that does nothing now, such as a tab command with no
    /// tab in front: there to be found, and to be given a key.
    dimmed:TabSearchEntry -> bool
    /// A row that is only a key to set: Enter records it, as Alt+Enter does.
    assignOnEnter:TabSearchEntry -> bool
    /// The right end of a row, read again after every change, as a switch may have turned.
    aside:string -> TabSearchEntry -> PaletteAside
    /// Whether the palette goes out of sight while a row's command runs, so the window it acts
    /// on is in front: not for a setting turned on or off, which the palette stays up to show.
    concealed:TabSearchEntry -> bool
    /// Hides the popup and releases foreground before running `choose`, for pages that directly
    /// activate another window or group.
    hideOnChoose:bool }

/// What a page's row shows besides its name: at the right, its detail, such as a value or a
/// page, with a down arrow when the value is picked from a list, or a switch, for a setting that
/// is on or off; just after the name, in the muted colour, its shortcut, as editors list theirs;
/// and a colour, for a row that stands for one, shown as a dot before the name.
/// small: the detail in a smaller type, for a note such as where a row opens rather than a value.
and PaletteAside = { detail:string; switch:bool option; swatch:Color option; shortcut:string; dropdown:bool; small:bool }

module private TabSearchNative =
    let EM_SETCUEBANNER = 0x1501
    [<DllImport("user32.dll", CharSet=CharSet.Unicode)>]
    extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, string lParam)

/// Keep the original choice indices for shortcuts, preview and undo, even when
/// the visible rows are grouped and only one variant of each theme is shown.
module private PaletteThemes =
    type Sample = {
        title:string; section:string; order:int; dark:bool; preferred:bool
        resolve:unit -> TabPalette * TabEffects }

    let samples (options:CommandChoice list) =
        let key = ChoiceShortcut.key SettingRows.presetId
        match options |> List.tryHead |> Option.bind(fun option -> option.shortcutKey) with
        | Some first when first.StartsWith(key "",StringComparison.Ordinal) ->
            let dark = ThemeService.currentIsDark()
            let prefs = Services.settings.appearance
            let current = PaletteEditing.selection dark prefs
            let selected = defaultArg current ThemePresets.customKey
            let active = ThemePresets.variantForProfile dark prefs
            let themes = ThemeRegistry.withCurrent current @ [ThemeDraft.custom prefs]
            ThemeGallery.groups themes
            |> List.collect(fun (_,section,items) -> items |> List.map(fun (_,theme) -> section,theme))
            |> List.indexed
            |> List.collect(fun (order,(section,theme)) ->
                let natural = ThemeRegistry.availableSide dark theme
                let preferred = if theme.id=selected then active else natural
                ThemeRegistry.choiceKeys theme |> List.map(fun id ->
                    let side = if id=theme.id then natural else not natural
                    let resolve() =
                        let candidate =
                            if theme.id=selected && side=active then prefs
                            elif theme.id=ThemePresets.customKey then PaletteEditing.chooseCustomVariant dark side prefs
                            else PaletteEditing.chooseVariant dark side theme.id prefs
                        ThemePresets.profile dark candidate
                    let name = PaletteEditing.presetLabel side prefs theme
                    key id,{ title=(if side=dark then name else PaletteEditing.variantLabel side name)
                             section=section; order=order; dark=side; preferred=side=preferred; resolve=resolve }))
            |> Map.ofList
        | _ -> Map.empty

    let mode query =
        let text = SearchText.key query |> fun value -> value.Trim()
        let mentions label =
            let name = SearchText.key (tr label)
            text=name || text.StartsWith(name+" ",StringComparison.CurrentCulture)
        match mentions Strings.Appearance.dark,mentions Strings.Appearance.light with
        | true,false -> Some true
        | false,true -> Some false
        | _ -> None

/// A search box in the switcher's look: over the tabs, where Enter or a click switches to the
/// window, or, as the command palette, over pages of commands and the like, where it runs the
/// command. Type to filter. It remembers the chosen window scope; Tab, or clicking the line
/// under the box, goes round the scopes. A command that leaves a
/// choice shows it in place, with Esc or Backspace the way back. Esc or clicking elsewhere
/// closes it. Used once, then disposed.
/// pick: what a chosen window is for, switching to it unless given; within: an area on screen to
/// open over instead of high on the active screen; prompt: the hint in the empty box; rows and
/// width: how many rows show and how wide it is, in logical pixels; pages: the pages beside the
/// windows, or in their place with windows false; scope: the one to open on.
type TabSearchForm(tabs:TabSearchEntry list, group:IntPtr list, ?settings:ISettings,
                   ?pick:IntPtr -> unit, ?pickMany:IntPtr list -> unit, ?confirmText:int -> string, ?blocked:IntPtr -> bool, ?within:Rectangle, ?prompt:string, ?rows:int, ?width:int,
                   ?pages:PalettePage list, ?scope:PaletteScope, ?windows:bool, ?screen:Screen, ?fixedGroup:IntPtr,
                   ?tagSearch:WindowTagSearch, ?tagEditor:TagEditorPage,
                   ?windowShortcut:TabSearchEntry -> ShortcutAssignment option, ?windowShortcutText:TabSearchEntry -> string) =
    let rowHeight = TabSearchMetrics.rowHeight
    let visibleRows = defaultArg rows TabSearchMetrics.visibleRows
    let windows = defaultArg windows true
    /// Alt+Enter on a window: the key given to it, when the box is told how; and the key it has.
    let windowShortcut = defaultArg windowShortcut (fun _ -> None)
    let windowShortcutText = defaultArg windowShortcutText (fun _ -> "")
    let palette = SettingsColors.current()
    let windowPrompt = defaultArg prompt (tr Strings.TabSearch.prompt)
    let pages = defaultArg pages []
    let requested = scope
    let pick = defaultArg pick (fun hwnd -> OS().windowFromHwnd(hwnd).setForegroundOrRestore(false))
    let explicitSelection = confirmText.IsSome
    let blocked = defaultArg blocked (fun _ -> false)
    let mutable marked : Set<IntPtr> option = if explicitSelection then Some Set.empty else None
    let mutable rangeAnchor : IntPtr option = None
    let area =
        match within with
        | Some box -> Screen.FromRectangle(box).WorkingArea
        | None -> (screen |> Option.defaultWith(fun () -> Screen.FromHandle(WinUserApi.GetForegroundWindow()))).WorkingArea
    let padding = Dpi.scale 12
    let radius = Dpi.scale 12
    let boxHeight = Dpi.scale 40
    /// A row's height: a name chosen moves up to this line as its choices or its box open under
    /// it, and stays where its row had it rather than jump up.
    let scopeHeight = Dpi.scale rowHeight
    let ended = Event<unit>()
    let mutable closed = false
    /// Out of sight while a command runs, see-through and still in front (see conceal): not closed.
    let mutable hiding = false
    let mutable shadow : TaskSwitchShadow option = None
    let onWindow hwnd = tagSearch |> Option.map(fun index -> index.On hwnd) |> Option.defaultValue []
    let tagItems = tagSearch |> Option.map(fun index -> index.Entries) |> Option.defaultValue []
    let mutable tagRows : (TreeListItem * TabSearchEntry)[] = [||]
    let mutable tagScope = WindowSearch
    let mutable tagQuery = TagSearch.Ordinary
    let mutable matchingCount = 0
    let filteringTags() = match tagQuery with TagSearch.Filter _ -> true | _ -> false
    let items =
        tabs |> List.map(fun entry ->
            let tags = onWindow entry.hwnd
            let entry =
                if tags.IsEmpty then entry else
                let labels = tags |> List.map WindowTags.label
                {entry with keywords=entry.keywords @ List.map SearchText.key labels}
            let item = TreeListItem(entry.title,Values=[|"";TabSearch.source entry|])
            item.Dimmed <- blocked entry.hwnd
            match ImgHelper.knownWindowIcon (OS().windowFromHwnd entry.hwnd) with
            | Some icon -> item.Icon <- icon
            | None -> item.Glyph <- WindowGlyph
            item,entry) |> Array.ofList
    let pickIds = lazy (items |> Array.map(fun (row,entry) -> row,entry.hwnd) |> dict)
    let byWindow = lazy (items |> Array.map(fun (row,entry) -> entry.hwnd,(row,entry)) |> Map.ofArray)
    // A match on the tag shows the entire group. A match on a window shows just
    // matching children. Each occurrence borrows its icon from the window row.
    let expandedTags query =
        let score = TabSearch.order query
        let groups =
            tagItems |> List.choose(fun (header,color,members) ->
                let matched = score header
                let found =
                    match matched with
                    | Some rank -> members |> List.map(fun entry -> entry,rank)
                    | None ->
                        members |> List.choose(fun entry -> score entry |> Option.map(fun rank -> entry,rank))
                        |> List.sortBy snd
                match matched,found with
                | None,[] -> None
                | _ ->
                    let count = tr (Strings.TabSearch.windows found.Length)
                    let root = TreeListItem(header.title,Values=[|"";count|],Swatch=Some color,Expanded=not found.IsEmpty)
                    let children =
                        found |> List.map(fun (entry,_) ->
                            let source,_ = byWindow.Value.[entry.hwnd]
                            let row = TreeListItem(entry.title,Values=[|"";""|],Icon=source.Icon,Glyph=source.Glyph,Dimmed=source.Dimmed)
                            root.Add(row),entry)
                    let priority,first =
                        match matched with
                        | Some rank -> rank,root
                        | None -> snd found.Head,fst children.Head
                    Some(priority,first,(root,{header with program=count})::children))
            |> List.sortBy(fun (rank,_,_) -> rank)
        tagRows <- groups |> List.collect(fun (_,_,rows) -> rows) |> Array.ofList
        tagRows,groups |> List.tryHead |> Option.map(fun (_,first,_) -> first)
    // An icon changed since shows the next time.
    do if not tabs.IsEmpty then ImgHelper.refreshWindowIcons (tabs |> List.map(fun entry -> entry.hwnd))
    let groupItems = items |> Array.filter(fun (_,entry) -> List.contains entry.hwnd group)
    let pageItems =
        pages |> List.map(fun page ->
            page.scope,
            page.entries |> List.map(fun entry ->
                let item = TreeListItem(entry.title,Values=[|"";""|],Glyph=page.glyph,Dimmed=page.dimmed entry)
                let iconWindows = page.icons entry
                if not iconWindows.IsEmpty then
                    match iconWindows |> List.choose(fun hwnd -> ImgHelper.knownWindowIcon (OS().windowFromHwnd hwnd)) with
                    | first::rest ->
                        item.Icon <- first
                        item.MoreIcons <- rest
                    | [] -> () // Keep the page's glyph until app icons are available.
                item,entry) |> Array.ofList)
        |> Map.ofList
    do
        let iconWindows = pages |> List.collect(fun page -> page.entries |> List.collect page.icons)
        if not iconWindows.IsEmpty then ImgHelper.refreshWindowIcons iconWindows
    let preferred =
        settings |> Option.map(fun api -> api.getValue("tabSearchScope") :?> string)
        |> Option.defaultValue SettingsCatalog.tabSearchScopeDefault
        |> SettingsCatalog.normalizeTabSearchScope
    /// Only when the group is worth searching on its own and is not every tab.
    let canSwitchScope = fixedGroup.IsNone && groupItems.Length>1 && groupItems.Length<items.Length
    let initialWindowScope = if fixedGroup.IsSome || (groupItems.Length>1 && preferred<>"All") then GroupTabs else AllTabs
    /// In Tab order: the group and every window, or the one of them there is, then the pages;
    /// the pages alone for the command palette.
    let scopes =
        (if not windows then [] elif canSwitchScope then [GroupTabs;AllTabs] else [initialWindowScope]) @ [for page in pages -> page.scope]
    let mutable scope =
        match requested with
        | Some wanted when List.contains wanted scopes -> wanted
        | _ -> if windows then initialWindowScope else List.head scopes
    /// The choices a command left, over the scope's rows while they are up: the command's name,
    /// the rows, what choosing one does, and the search typed before, for the way back.
    let mutable choices : (string * (TreeListItem * TabSearchEntry)[] * (TabSearchEntry -> CommandChoice) * string) list = []
    let initialTags = tagEditor |> Option.map(fun editor -> editor.listTags())
    let mutable tagSection = Overview
    let editingTag() =
        tagEditor.IsSome && choices.Length>1 && (match tagSection with Members _ -> false | _ -> true)
    /// A value asked for, on top of the choices with no rows of its own, with why the last one
    /// typed was not taken.
    let mutable asking : (CommandQuestion * string option) option = None
    let rowsOf target = match target with GroupTabs -> groupItems | AllTabs -> items | other -> pageItems.[other]
    let scoped() =
        match choices,tagQuery with
        | (_,rows,_,_)::_,_ -> rows
        | [],TagSearch.Browse _ -> tagRows
        | [],TagSearch.Filter _ -> items
        | [],TagSearch.Ordinary -> rowsOf scope
    let page() = pages |> List.tryFind(fun page -> page.scope=scope)
    let currentPrompt() =
        match asking,choices,page() with
        | Some(question,_),_,_ -> question.prompt
        | None,_::_,_ -> tr Strings.TabSearch.choicePrompt
        | None,[],Some page -> page.prompt
        | None,[],None when tagScope=TagNames -> tr Strings.Tags.search.caption
        | None,[],None -> windowPrompt
    let currentEmpty (query:string) =
        match asking,choices,page() with
        | Some(question,error),_,_ -> error |> Option.defaultValue question.hint
        | None,[_],_ when tagEditor.IsSome && String.IsNullOrWhiteSpace query -> tr Strings.Tags.empty
        | None,[_;_],_ when tagEditor.IsSome && not (editingTag()) && String.IsNullOrWhiteSpace query -> tr Strings.Tags.noWindows
        | None,_::_,_ -> tr Strings.TabSearch.noChoices
        | None,[],Some page -> if page.entries.IsEmpty && String.IsNullOrWhiteSpace query then page.noEntries else page.noMatches
        | None,[],None when tagItems.Length=0 && tagQuery=TagSearch.Browse "" -> tr Strings.Tags.empty
        | None,[],None -> tr Strings.TabSearch.noMatches
    let input = new TextBox(Font=SettingsUi.defaultBodyFont(),BorderStyle=BorderStyle.None,Tag="search-input",
                            BackColor=palette.surface,ForeColor=palette.text,
                            AccessibleName=currentPrompt())
    // No outline: a line under it parts the box from the rows, as a launcher's search does.
    let searchBox = new SettingsSearchBox(input,Dock=DockStyle.Top,Height=boxHeight,Underlined=true)
    /// Room between that line and the first row's highlight.
    let underGap = Dpi.scale 6
    /// Smaller than the segments' text, as key caps are.
    let keyFont = SettingsUi.font (SettingsUi.defaultFamily()) 8.5f FontStyle.Regular
    let caption target =
        match target with
        | GroupTabs -> tr (Strings.TabSearch.groupTabs groupItems.Length)
        | AllTabs -> tr (Strings.TabSearch.allTabs items.Length)
        | other -> pages |> List.tryFind(fun page -> page.scope=other) |> Option.map(fun page -> page.caption) |> Option.defaultValue ""
    /// Where a key's caps go: shorter than the segments, and in the middle of the line.
    let keyHeight() = Dpi.scale 20
    let keyCap x (label:string) =
        Rectangle(x,(scopeHeight-keyHeight())/2,KeyCaps.width keyFont (keyHeight()) label,keyHeight())
    /// One switch for the scope: the listed rows' segment is filled, the others are where Tab or a
    /// click goes, and the key cap beside them names the key. A single segment when there is no choice.
    let segments() =
        let height = scopeHeight-Dpi.scale 8
        let top = (scopeHeight-height)/2
        let width text = TextRenderer.MeasureText(text,SettingsUi.defaultBodyFont(),Size.Empty,TextFormatFlags.NoPadding).Width+Dpi.scale 24
        let inset = Dpi.scale 2
        let placed,right =
            scopes |> List.mapFold(fun x target ->
                let bounds = Rectangle(x,top+inset,width (caption target),height-inset*2)
                (target,bounds),bounds.Right) inset
        let outline = Rectangle(0,top,right+inset,height)
        let key = keyCap (outline.Right+Dpi.scale 12) "Tab"
        placed,outline,(if scopes.Length>1 then Some key else None)
    let backButton =
        let size = Dpi.scale 28
        { new SettingsActionButton(Name="palette-back",Kind=SettingsButtonKind.Subtle,
                                   AccessibleName=tr Strings.MouseGestures.back,AccessibleDescription="Esc",
                                   TabStop=false,Visible=false,Cursor=Cursors.Hand,
                                   Bounds=Rectangle(0,(scopeHeight-size)/2,size,size)) with
            override this.OnPaint(e) =
                base.OnPaint(e)
                let g = e.Graphics
                KeyCaps.outline g this.ClientRectangle palette
                let ink = if SystemInformation.HighContrast && this.IsPressed then SystemColors.HighlightText else palette.text
                let cx,cy = float32 this.Width/2.0f,float32 this.Height/2.0f
                let em = float32(Dpi.scale 12)
                if not (UiFace.glyph g 0xE76B (RectangleF(cx-em/2.0f,cy-em/2.0f,em,em)) ink) then
                    let s = float32(Dpi.scaleF 3.5)
                    use pen = new Pen(ink,float32(Dpi.scaleF 1.4),StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round,LineJoin=Drawing2D.LineJoin.Round)
                    g.DrawLines(pen,[|PointF(cx+s/2.0f,cy-s);PointF(cx-s/2.0f,cy);PointF(cx+s/2.0f,cy+s)|]) }
    let escapeButton =
        { new SettingsActionButton(Name="palette-escape",Kind=SettingsButtonKind.Subtle,Text="Esc",Font=keyFont,
                                   AccessibleName=tr Strings.MouseGestures.back,AccessibleDescription="Esc",
                                   TabStop=false,Visible=false,Cursor=Cursors.Hand,Bounds=keyCap 0 "Esc",
                                   Anchor=(AnchorStyles.Top ||| AnchorStyles.Right)) with
            override this.OnPaint(e) =
                base.OnPaint(e)
                KeyCaps.outline e.Graphics this.ClientRectangle palette }
    /// The chosen row, once the list below is made.
    let mutable chosenRow : unit -> obj = fun () -> null
    /// Choice row numbers start at one again. Never pass them to the underlying page.
    let shortcutFor entry =
        match asking,choices,page() with
        | Some _,_,_ -> None
        | _,(_,_,choice,_)::_,_ ->
            (choice entry).shortcutKey |> Option.map ShortcutAssignment.forKey
        | _,[],Some page -> page.shortcut entry
        | _,[],None when tagQuery<>TagSearch.Ordinary -> None
        | _,[],None -> windowShortcut entry
    let canAssign() =
        let chosen = chosenRow()
        scoped() |> Array.exists(fun (row,entry) -> obj.ReferenceEquals(row,chosen) && (shortcutFor entry).IsSome)
    let choiceKeyText (option:CommandChoice) =
        option.shortcutKey |> Option.map(fun key -> SettingsShortcut.text (Services.program.getHotKey key)) |> Option.defaultValue ""
    /// The shortcut editor over the chosen row while one is being set, with its row.
    let mutable assigning : (TreeListItem * SettingsShortcutInput) option = None
    let tagAdd =
        tagEditor |> Option.map(fun _ ->
            new SettingsActionButton(Name="tag-add",Kind=SettingsButtonKind.Subtle,TabStop=false,
                                     AccessibleDescription="Ctrl+N",Visible=false,Cursor=Cursors.Hand))
    let mutable hovered : PaletteScope option = None
    let scopeLine =
        { new Panel(Name="palette-scope",Dock=DockStyle.Top,Height=scopeHeight,BackColor=palette.surface) with
            override this.OnPaint(e) =
                base.OnPaint(e)
                let p = palette
                let g = e.Graphics
                g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                let rounded (bounds:Rectangle) radius =
                    SettingsShapes.rounded (RectangleF(float32 bounds.X+0.5f,float32 bounds.Y+0.5f,float32 bounds.Width-1.0f,float32 bounds.Height-1.0f)) (float32(Dpi.scale radius))
                let centred = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.VerticalCenter
                // A key, not another segment: its outline alone, as keys are shown everywhere.
                let drawKey (cap:Rectangle) (label:string) = KeyCaps.draw g keyFont cap.X cap.Y cap.Height label p |> ignore
                let drawBack caption =
                    // Window icon counts can vary widely. Keep both ends fixed as the list changes.
                    let gap = Dpi.scale 8
                    let left = backButton.Right+Dpi.scale 10
                    let left =
                        match tagSection with
                        | Members(_,Some color) ->
                            let size = Dpi.scale 12
                            TagDot.draw g p.surface 0.0 (Rectangle(left,(scopeHeight-size)/2,size,size)) color
                            left+size+gap
                        | _ -> left
                    let edge = match tagAdd with Some button when button.Visible -> button.Left | _ -> escapeButton.Left
                    let bounds = Rectangle(left,0,max 0 (edge-gap-left),scopeHeight)
                    TextRenderer.DrawText(g,caption,SettingsUi.defaultBodyFont(),bounds,p.text,
                                          TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis)
                match tagSection,choices,tagQuery,tagSearch with
                | Members _,[(caption,rows,_,_);_],_,_ ->
                    drawBack (sprintf "%s (%d)" caption rows.Length)
                | _,(caption,_,_,_)::_,_,_ -> drawBack caption
                | _,[],TagSearch.Filter(ids,_),Some index ->
                    let names = index.Names ids |> String.concat " + "
                    drawBack (names+"   ·   "+tr (Strings.TabSearch.windows matchingCount))
                | _,[],TagSearch.Ordinary,_ ->
                    let placed,outline,key = segments()
                    use frame = rounded outline 8
                    use border = new Pen(p.border)
                    g.DrawPath(border,frame)
                    for target,bounds in placed do
                        let current = target=scope
                        if current then
                            use shape = rounded bounds 6
                            use fill = new SolidBrush(if SystemInformation.HighContrast then SystemColors.Highlight else p.selection)
                            g.FillPath(fill,shape)
                        let color =
                            if current && SystemInformation.HighContrast then SystemColors.HighlightText
                            elif current || hovered=Some target then p.text
                            else p.muted
                        TextRenderer.DrawText(g,caption target,SettingsUi.defaultBodyFont(),bounds,color,centred)
                    key |> Option.iter(fun cap -> drawKey cap "Tab")
                | _ -> () }
    let pickerHints multiSelect =
        let click = tr Strings.TabMenu.click
        if explicitSelection then
            [ tr Strings.TabMenu.pickToggle,click
              tr Strings.TabMenu.pickRange,"Shift+"+click ]
        else
            [ (if multiSelect then tr Strings.TabMenu.pickToggle else tr Strings.TabMenu.pickAdd),click
              tr Strings.TabMenu.pickMultiple,"Ctrl+"+click
              tr Strings.TabMenu.pickRange,"Shift+"+click ]
    let pickerHintText multiSelect =
        pickerHints multiSelect |> List.map(fun (label,keys) -> keys+" "+label) |> String.concat " · "
    let hintRowHeight = Dpi.scale (if pickMany.IsSome then 24 else 28)
    let confirmWidth =
        match confirmText with
        | Some label -> max (Dpi.scale 120) (TextRenderer.MeasureText(label 9999,SettingsUi.defaultBodyFont()).Width+TextRenderer.MeasureText("Ctrl + ↵",SettingsUi.defaultBodyFont()).Width+Dpi.scale 36)
        | None -> Dpi.scale 76
    /// Keep each gesture beside its caption when the footer needs another line.
    let hintGap = 4
    let hintJoinPadding = 4 // Two logical pixels on each side of the plus sign.
    let captionFlags = TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.SingleLine
    let layoutHints (g:Graphics) multiSelect available =
        let left = Dpi.scale 10
        let mutable x,y = left,0
        let measure (label:string) = TextRenderer.MeasureText(g,label,keyFont,Size(Int32.MaxValue,hintRowHeight),captionFlags).Width
        let firstWidth = max (measure (tr Strings.TabMenu.pickToggle)) (measure (tr Strings.TabMenu.pickAdd))
        let placed =
            pickerHints multiSelect |> List.mapi(fun index (caption,keys) ->
                let labelWidth = measure caption
                let slot = if index=0 then firstWidth else labelWidth
                let captionOffset = KeyCaps.widthWithJoinPadding hintJoinPadding keyFont (keyHeight()) keys+Dpi.scale hintGap
                let width = captionOffset+slot
                if x>left && x+width>available then
                    x <- left
                    y <- y+hintRowHeight
                let capLeft = x
                let bounds = Rectangle(x+captionOffset,y,labelWidth,hintRowHeight)
                x <- x+width+Dpi.scale 24
                caption,keys,bounds,capLeft)
        placed,y+hintRowHeight
    let footerHeight =
        if pickMany.IsSome then
            let width = min (Dpi.scale (defaultArg width 640)) (area.Width-Dpi.scale 32)-2*padding
            use g = Graphics.FromHwnd(IntPtr.Zero)
            let height = layoutHints g explicitSelection (width-confirmWidth-Dpi.scale 8) |> snd
            if explicitSelection then max (Dpi.scale 28) height else height
        elif pages.IsEmpty && (tabs |> List.forall(fun entry -> (windowShortcut entry).IsNone)) then 0
        else hintRowHeight
    let mutable hiddenSelectionCount = 0
    let mutable footerNote : (string * bool) option = pickMany |> Option.map(fun _ -> pickerHintText false,false)
    let confirm = pickMany |> Option.map(fun _ ->
        new SettingsActionButton(Text=(confirmText |> Option.map(fun label -> label 0) |> Option.defaultValue (tr Strings.TabMenu.confirmSelection)),Kind=SettingsButtonKind.Primary,
                                 Dock=(if explicitSelection then DockStyle.None else DockStyle.Right),Width=confirmWidth,Enabled=false,Visible=explicitSelection))
    let footer =
        { new Panel(Dock=DockStyle.Bottom,Height=footerHeight,BackColor=palette.surface) with
            override this.OnPaint(e) =
                base.OnPaint(e)
                let p = palette
                let g = e.Graphics
                let mutable hintLeft = this.ClientSize.Width - (confirm |> Option.map(fun button -> button.Width) |> Option.defaultValue 0)
                if canAssign() then
                    g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    let label = tr Strings.TabSearch.setShortcut
                    let labelWidth = TextRenderer.MeasureText(label,keyFont,Size.Empty,TextFormatFlags.NoPadding).Width
                    let height = keyHeight()
                    let width = KeyCaps.width keyFont height "Alt+Enter"
                    let left = this.ClientSize.Width-Dpi.scale 4-width
                    KeyCaps.draw g keyFont left ((this.ClientSize.Height-height)/2) height "Alt+Enter" p |> ignore
                    hintLeft <- left-Dpi.scale 8-labelWidth
                    TextRenderer.DrawText(g,label,keyFont,Rectangle(hintLeft,0,labelWidth+Dpi.scale 4,this.ClientSize.Height),
                                          (if SystemInformation.HighContrast then SystemColors.WindowText else p.accentText),
                                          TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.VerticalCenter)
                match footerNote with
                | Some _ when pickMany.IsSome && (not explicitSelection || hiddenSelectionCount=0) ->
                    let hints,height = layoutHints g marked.IsSome hintLeft
                    let top = (this.ClientSize.Height-height)/2
                    for caption,keys,bounds,capLeft in hints do
                        // Share the text box with the caps so DPI rounding cannot shift their baselines.
                        let capTop = bounds.Y+top+(hintRowHeight-keyHeight())/2
                        let label = Rectangle(bounds.X,capTop,bounds.Width,keyHeight())
                        TextRenderer.DrawText(g,caption,keyFont,label,p.text,captionFlags)
                        KeyCaps.drawWithJoinPadding hintJoinPadding g keyFont capLeft capTop (keyHeight()) keys p |> ignore
                | Some(text,refused) ->
                    // Red only for a refusal; where a key came from is just news.
                    let color =
                        if SystemInformation.HighContrast then SystemColors.WindowText
                        elif not refused then p.muted
                        else p.error
                    let left = Dpi.scale 4
                    TextRenderer.DrawText(g,text,keyFont,Rectangle(left,0,max 0 (hintLeft-Dpi.scale 16-left),this.ClientSize.Height),color,
                                          TextFormatFlags.NoPrefix ||| TextFormatFlags.VerticalCenter ||| (if explicitSelection then TextFormatFlags.WordBreak else TextFormatFlags.SingleLine ||| TextFormatFlags.EndEllipsis))
                | None -> () }
    do confirm |> Option.iter(fun button ->
        footer.Controls.Add button
        if explicitSelection then
            button.ShortcutText <- "Ctrl + ↵"
            button.AccessibleDescription <- "Ctrl+Enter"
            footer.Layout.Add(fun _ ->
                let height = Dpi.scale 28
                button.SetBounds(footer.ClientSize.Width-button.Width,(footer.ClientSize.Height-height)/2,button.Width,height))
        footer.AccessibleName <- pickerHintText false)
    let setFooterNote note =
        footerNote <- note
        footer.Invalidate()
    // Match the name's 10 px inset plus the leading padding added by DrawText.
    let programColumn = TreeListColumn("",160,(if pickMany.IsSome then SelectionMarkColumn else TextColumn),RightAligned=true,RightPadding=12)
    /// Each right-end text's width, measured once: the rows are measured again at every keystroke.
    let asideWidths = Collections.Generic.Dictionary<string,int>()
    let tagButtons = [EditGlyph;DeleteGlyph]
    let columns =
        [ yield TreeListColumn("",0,TextColumn)
          yield programColumn
          if tagEditor.IsSome then yield TreeListColumn("",60,ActionColumn,Overlay=true) ]
    let list = new SettingsTreeList(columns,
                                    ShowHeader=false,ShowExpanders=false,ClickableRows=true,ExpandOnDoubleClick=tagEditor.IsSome,
                                    RowHeight=rowHeight,IconSize=TabSearchMetrics.iconSize,TabStop=false,KeepScrollRoom=true,
                                    ScrollBarWidth=padding-1,ShowTruncatedNameTip=(scope<>GroupScope),
                                    BackColor=palette.surface,ForeColor=palette.text,
                                    // The look it opened with, as the rest of the box keeps: a theme
                                    // tried from its choices showed rows in the new theme on the old.
                                    FixedColors=Some palette)
    do
        chosenRow <- fun () -> box list.SelectedItem
        if tagEditor.IsSome then
            list.ActionIconSize <- Some 16
            list.GlyphTips <- Map.ofList [RemoveGlyph,tr Strings.Tags.removeWindow;AddGlyph,tr Strings.Tags.add]
    let empty = new Label(Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Visible=false,
                          Font=SettingsUi.defaultBodyFont(),BackColor=palette.surface,ForeColor=palette.muted,
                          Text=tr Strings.TabSearch.noMatches)
    /// Where a value is typed, under the line naming what asks for it: the settings pages' box,
    /// with what is accepted under it, or why the last value was not.
    let askPanel = new Panel(Dock=DockStyle.Fill,Visible=false,BackColor=palette.surface)
    let askNote = new Label(AutoSize=false,Font=SettingsUi.defaultBodyFont(),BackColor=palette.surface,ForeColor=palette.muted,
                            UseMnemonic=false,TextAlign=ContentAlignment.TopLeft)
    /// The box the value is typed in, and its text.
    let mutable askBox : (SettingsInputFrame * TextBox) option = None
    /// The colour box, while a colour is asked for: its picker is a popup the palette must not
    /// close for.
    let mutable colorBox : LinkedColorInput option = None
    let form =
        let f =
            { new Form() with
                override this.CreateParams =
                    let createParams = base.CreateParams
                    createParams.ExStyle <- createParams.ExStyle ||| WindowsExtendedStyles.WS_EX_TOOLWINDOW
                                            ||| WindowsExtendedStyles.WS_EX_TOPMOST ||| WindowsExtendedStyles.WS_EX_COMPOSITED
                    createParams
                override this.OnPaint(e) =
                    base.OnPaint(e)
                    // Windows 11 outlines it with its own rounded corners.
                    if not SystemCorners.supported.Value then
                        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                        use outline = SettingsShapes.rounded (SettingsShapes.outlineRect this.ClientSize.Width this.ClientSize.Height) (float32 radius)
                        use border = new Pen(palette.border)
                        e.Graphics.DrawPath(border,outline) }
        // One size whatever is typed or listed, so the box does not jump about while filtering.
        let tagHeight = tagItems |> List.sumBy(fun (_,_,members) -> members.Length+1)
        // The expanded tag list uses the scope line's row for its first result.
        let longest = max (tagHeight-1) (scopes |> List.map(fun target -> (rowsOf target).Length) |> List.max)
        let results = match initialTags with Some tags -> max 6 tags.Length | None -> longest
        let rows = max 1 (min visibleRows results)
        // Wide enough for every scope's segment and the key beside them.
        let _,outline,key = segments()
        let segmentsWidth = (match key with Some cap -> cap.Right | None -> outline.Right)+padding*2
        let footerGap = if footerHeight>0 then Dpi.scale 5 else 0
        let bottomPadding = if footerHeight>0 then footerGap else padding
        let resultsHeight = scopeHeight+rows*Dpi.scale rowHeight
        let size = Size(min (max (Dpi.scale (defaultArg width 640)) segmentsWidth) (area.Width-Dpi.scale 32),padding+bottomPadding+boxHeight+underGap+resultsHeight+footerGap+footerHeight)
        f.AutoScaleMode <- AutoScaleMode.None
        f.FormBorderStyle <- FormBorderStyle.None
        f.ShowInTaskbar <- false
        f.StartPosition <- FormStartPosition.Manual
        f.TopMost <- true
        f.Font <- SettingsUi.defaultBodyFont()
        f.BackColor <- palette.surface
        f.ForeColor <- palette.text
        f.Padding <- Padding(padding,padding,padding,bottomPadding)
        f.ClientSize <- size
        // High on the screen, where a search box is expected, rather than centred; or centred
        // over the area it was opened for, kept on the screen.
        f.Location <-
            match within with
            | Some box ->
                Point(max area.Left (min (area.Right-size.Width) (box.X+(box.Width-size.Width)/2)),
                      max area.Top (min (area.Bottom-size.Height) (box.Y+(box.Height-size.Height)/2)))
            | None -> Point(area.Left+(area.Width-size.Width)/2,area.Top+area.Height/5)
        // Docking runs from the last added: the box on top, then the scope, then the results.
        f.Controls.Add(list)
        f.Controls.Add(empty)
        f.Controls.Add(askPanel)
        f.Controls.Add(footer)
        f.Controls.Add(scopeLine)
        f.Controls.Add(new Panel(Dock=DockStyle.Top,Height=underGap,BackColor=palette.surface))
        f.Controls.Add(searchBox)
        // The list runs on into the right padding, up to the outline, its scroll bar's column as
        // wide as that padding: a row's highlight then stands as far from the right edge as from
        // the left, rather than the padding and the column both.
        let placeList() =
            let topBox = if editingTag() then 0 else boxHeight
            let top = padding+topBox+underGap+scopeLine.Height
            let bottom = f.ClientSize.Height-bottomPadding-footer.Height-footerGap
            list.Bounds <- Rectangle(padding,top,max 1 (f.ClientSize.Width-padding-1),max 0 (bottom-top))
        f.Layout.Add(fun _ -> placeList())
        placeList()
        // In front, it leaves the group it was opened over lit, see ForegroundOverlays.
        f.HandleCreated.Add(fun _ -> ForegroundOverlays.add f.Handle)
        f.HandleDestroyed.Add(fun _ -> ForegroundOverlays.remove f.Handle)
        if f.IsHandleCreated then ForegroundOverlays.add f.Handle
        if not (SystemCorners.keep f (fun () -> palette.border)) then
            use shape = SettingsShapes.rounded (RectangleF(0.0f,0.0f,float32 size.Width,float32 size.Height)) (float32 radius)
            f.Region <- new Region(shape)
        f
    let entryOf (item:TreeListItem) = scoped() |> Array.pick(fun (row,entry) -> if obj.ReferenceEquals(row,item) then Some entry else None)
    let setPrompt() =
        let prompt = currentPrompt()
        input.AccessibleName <- prompt
        form.AccessibleName <- if tagEditor.IsSome then tr Strings.Tags.manage.caption else prompt
        if input.IsHandleCreated then
            TabSearchNative.SendMessage(input.Handle,TabSearchNative.EM_SETCUEBANNER,IntPtr(1),prompt) |> ignore
    /// Lists the rows again for a value that changed, the chosen row kept.
    let mutable keptRow : IntPtr option = None
    let mutable promotedRow : (string * IntPtr) option = None
    /// The row chosen at each level a command's choices or value were opened from, chosen again
    /// on the way back rather than the first.
    let mutable backRows : IntPtr option list = []
    /// Every row a command's choices have had while the box was up, their icons let go with it.
    let choiceItems = Collections.Generic.HashSet<TreeListItem>()
    let releaseChoices rows =
        rows |> Seq.choose(fun (item,_) -> if choiceItems.Remove item then Some item else None)
        |> ImgHelper.disposeItems
    let themeRows = Collections.Generic.Dictionary<TreeListItem,PaletteThemes.Sample>()
    let samples = Collections.Generic.Dictionary<TreeListItem,Bitmap>()
    let paintTheme item (theme:PaletteThemes.Sample) (g:Graphics) (box:Rectangle) =
        match samples.TryGetValue item with
        | true,image when image.Size=box.Size -> g.DrawImageUnscaled(image,box.Location)
        | _ ->
            let image = new Bitmap(box.Width,box.Height,Imaging.PixelFormat.Format32bppPArgb)
            match samples.TryGetValue item with true,old -> old.Dispose() | _ -> ()
            samples.[item] <- image
            use surface = Graphics.FromImage image
            TabThemePreview.swatch surface (Rectangle(Point.Empty,box.Size)) theme.dark (theme.resolve())
            g.DrawImageUnscaled(image,box.Location)
    do form.Disposed.Add(fun _ -> for image in samples.Values do image.Dispose())
    /// A setting's values listed: each shown as the choice moves onto it, and whether one has been,
    /// so leaving without choosing puts the ticked value back.
    let mutable previewOptions : CommandChoice list = []
    let mutable previewed = false
    do if explicitSelection then list.RowSelection <- Some(fun _ -> false)
    /// The list's choice being set by the palette itself, not moved by the user.
    let mutable selecting = false
    let updateSelectionNote() =
        if explicitSelection then
            let selected = defaultArg marked Set.empty
            let visible = list.Roots |> Seq.map(fun row -> pickIds.Value.[row]) |> Set.ofSeq
            let hidden = Set.difference selected visible |> Set.count
            hiddenSelectionCount <- hidden
            let hint = if hidden=0 then pickerHintText true else String.Format(tr Strings.TabMenu.selectionHidden,hidden)
            setFooterNote (Some(hint,false))
            footer.AccessibleName <- hint
            confirm |> Option.iter(fun button ->
                button.Text <- confirmText.Value selected.Count
                button.Enabled <- not selected.IsEmpty)
    let apply() =
        let previousQuery = tagQuery
        tagQuery <-
            match tagSearch with
            | Some index when choices.IsEmpty && (scope=GroupTabs || scope=AllTabs) ->
                match tagScope with
                | WindowSearch -> index.Parse input.Text
                | TagNames ->
                    match index.Parse input.Text with
                    | TagSearch.Ordinary -> TagSearch.Browse input.Text
                    | query -> query
                | WithinTag id ->
                    match index.Parse input.Text with
                    | TagSearch.Filter(ids,word) -> TagSearch.Filter(ids.Add id,word)
                    | _ -> TagSearch.Filter(Set.singleton id,input.Text)
            | _ -> TagSearch.Ordinary
        if tagEditor.IsSome then
            searchBox.Visible <- not (editingTag())
            let button = tagAdd.Value
            let label =
                match tagSection,choices with
                | _,[_] -> Some(tr Strings.Tags.create)
                | Members _,[_;_] -> Some(tr Strings.TabMenu.addExisting)
                | _ -> None
            button.Visible <- label.IsSome
            label |> Option.iter(fun text ->
                button.Text <- "+  "+text.TrimEnd('…')
                button.AccessibleName <- text
                let right = escapeButton.Left-Dpi.scale 10
                let size = Dpi.scale 28
                let width = min (max size (right/2)) (TextRenderer.MeasureText(button.Text,button.Font).Width+Dpi.scale 20)
                button.SetBounds(right-width,(scopeHeight-size)/2,width,size))
        // Only show the line for scope controls or a way back.
        let lineHeight =
            match tagQuery with
            | TagSearch.Browse _ -> 0
            | TagSearch.Filter _ -> scopeHeight
            | TagSearch.Ordinary -> if windows || scopes.Length>1 || not choices.IsEmpty || asking.IsSome then scopeHeight else 0
        if scopeLine.Height<>lineHeight then scopeLine.Height <- lineHeight
        let showBack = lineHeight>0 && (not choices.IsEmpty || filteringTags())
        backButton.Visible <- showBack
        escapeButton.Visible <- showBack
        if tagQuery<>previousQuery then scopeLine.Invalidate()
        let query =
            match tagQuery with
            | TagSearch.Ordinary -> input.Text
            | TagSearch.Browse word | TagSearch.Filter(_,word) -> word
        // In their groups while nothing is typed; then the best matches first, those that can do
        // nothing for the window in front after the rest, unless named just as typed.
        let rankedRows() =
            let rows = List.ofArray (scoped())
            let rows =
                match tagQuery with
                | TagSearch.Filter(ids,_) ->
                    rows |> List.filter(fun (_,entry) ->
                        let here = onWindow entry.hwnd |> List.map(fun tag -> tag.tagId) |> Set.ofList
                        Set.isSubset ids here)
                | _ -> rows
            let searchable =
                match choices with
                | (_,_,choice,_)::_ when TabSearch.looksLikeKey input.Text ->
                    rows |> List.map(fun (row,entry) ->
                        let key = choiceKeyText (choice entry)
                        row,{ entry with keys=if key="" then [] else [key.ToLowerInvariant()] })
                | _ -> rows
            let searchable =
                match searchable with
                | (first,_)::_ when themeRows.ContainsKey first ->
                    let mode = PaletteThemes.mode input.Text
                    searchable |> List.filter(fun (item,entry) ->
                        let theme = themeRows.[item]
                        match mode with
                        | Some dark -> theme.dark=dark
                        | None -> theme.preferred || (entry.keys |> List.exists(fun key -> key.StartsWith(SearchText.key input.Text))))
                    |> List.sortBy(fun (item,_) -> themeRows.[item].order)
                | _ -> searchable
            let ranked = TabSearch.ranked query searchable
            if String.IsNullOrWhiteSpace input.Text then Array.ofList ranked
            else
                let typed = input.Text.Trim()
                let later ((item:TreeListItem,entry:TabSearchEntry),_) =
                    item.Dimmed && not (entry.title.Equals(typed,StringComparison.CurrentCultureIgnoreCase))
                let dimmed,live = ranked |> List.partition later
                Array.ofList (live @ dimmed)
        let shown,preferred =
            match tagQuery with
            | TagSearch.Browse _ -> expandedTags query
            | _ ->
                let ranked = rankedRows()
                let ordered =
                    match promotedRow with
                    | Some(query,hwnd) when query=input.Text && choices.IsEmpty ->
                        let first,others = ranked |> Array.partition(fun ((_,entry),_) -> entry.hwnd=hwnd)
                        Array.append first others
                    | _ -> ranked
                // Preserve display order for equal scores, including promoted and disabled rows.
                let first = if ordered.Length=0 then None else Some(fst (fst (Array.minBy snd ordered)))
                Array.map fst ordered,first
        if filteringTags() && matchingCount<>shown.Length then
            matchingCount <- shown.Length
            scopeLine.Invalidate()
        // At the right: the row's own detail (the program, a shortcut) or its switch.
        let aside (entry:TabSearchEntry) : PaletteAside =
            match choices,page() with
            | [],Some page -> page.aside input.Text entry
            | [],None when tagQuery<>TagSearch.Ordinary ->
                { detail=TabSearch.source entry; switch=None; swatch=None; shortcut=""; dropdown=false; small=false }
            | [],None ->
                let tags = onWindow entry.hwnd
                let labels = tags |> List.map WindowTags.label |> String.concat "  ·  "
                let detail = [labels; TabSearch.source entry] |> List.filter((<>) "") |> String.concat " · "
                { detail=detail; switch=None; swatch=tags |> List.tryHead |> Option.map(fun t -> t.tintColor)
                  shortcut=windowShortcutText entry; dropdown=false; small=false }
            | (_,_,choice,_)::_,_ -> { detail=TabSearch.source entry; switch=None; swatch=None; shortcut=choiceKeyText (choice entry); dropdown=false; small=false }
        let text (aside:PaletteAside) = aside.detail
        let asides = shown |> Array.map(fun (_,entry) ->
            let value = aside entry
            if blocked entry.hwnd then { value with detail=value.detail+" · "+tr Strings.TabMenu.pinnedProtected } else value)
        // Titles reclaim the fixed app column's spare space, including after filtering.
        let measure (aside:PaletteAside) =
            let value = text aside
            let key = (if aside.small then "small:" else "")+value
            match asideWidths.TryGetValue key with
            | true,width -> width
            | _ ->
                let font = if aside.small then SettingsUi.font (UiFace.small list.Font.FontFamily.Name) (list.Font.SizeInPoints*0.86f) FontStyle.Regular else list.Font
                let width = TextRenderer.MeasureText(value,font,Size(Int32.MaxValue,Dpi.scale rowHeight),TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine).Width
                asideWidths.[key] <- width
                width
        let programWidth =
            asides |> Array.fold(fun width aside ->
                let switch =
                    if aside.switch.IsSome then Dpi.scale 44
                    elif aside.dropdown then Dpi.scale 18
                    elif aside.swatch.IsSome then Dpi.scale 22
                    else 0
                max width (switch+measure aside)) 0
        let templates =
            match choices with
            | (_,rows,choice,_)::_ when rows.Length>0 -> not (choice (snd rows.[0])).templateTargets.IsEmpty
            | _ -> false
        list.IconsAfterName <- templates
        list.CellGap <- if templates then 8 else 16
        columns.Head.Width <- if templates then 166 else 0
        programColumn.RightAligned <- not templates
        if tagEditor.IsSome then
            list.RowActions <-
                match tagSection,choices with
                | _,[_] -> tagButtons
                | Members _,[_;_] -> [RemoveGlyph]
                | Members _,[_;_;_] -> [AddGlyph]
                | _ -> []
            programColumn.RightPadding <- if list.RowActions.IsEmpty then 12 else SettingsTreeList.OverlayReach list.RowActions.Length
        programColumn.Width <- if templates then 0 else max 48 (min 300 (int(Math.Ceiling(float programWidth/Dpi.currentFactor()))+list.CellGap/2+programColumn.RightPadding))
        shown |> Array.iteri(fun index (item,entry) ->
            let aside = asides.[index]
            if tagEditor.IsSome then item.AlwaysShowActions <- not list.RowActions.IsEmpty
            item.Values.[1] <- text aside
            item.Switch <- aside.switch
            item.Suffix <- aside.shortcut
            item.Dropdown <- aside.dropdown
            item.SmallValue <- aside.small
            // A colour setting's value: its dot before its code at the right, as the settings pages show it.
            item.ValueSwatch <- aside.swatch
            item.Highlights <- [| TabSearch.highlights query entry.title; TabSearch.highlights query item.Values.[1] |]
            // A key typed lights up in the shortcut beside the name, as a word does in the name.
            item.SuffixHighlights <- if TabSearch.looksLikeKey input.Text then TabSearch.highlights input.Text aside.shortcut else [])
        list.Roots.Clear()
        list.ReserveIconSpace <- not choices.IsEmpty && not (editingTag())
        list.ShowExpanders <- match tagQuery with TagSearch.Browse _ -> true | _ -> false
        for row,_ in shown do if isNull row.Parent then list.Roots.Add row
        list.Rebuild()
        updateSelectionNote()
        let chosen =
            // The row chosen before, while the same rows are listed again for a value that changed.
            keptRow |> Option.bind(fun hwnd -> shown |> Array.tryFind(fun (_,candidate) -> candidate.hwnd=hwnd))
            |> Option.map fst
            |> Option.orElse preferred
        selecting <- true
        try list.SelectedItem <- Option.toObj chosen finally selecting <- false
        chosen |> Option.iter list.EnsureVisible
        empty.Text <- currentEmpty input.Text
        // A value being typed has the place of the rows to itself.
        list.Visible <- shown.Length>0 && asking.IsNone
        empty.Visible <- shown.Length=0 && asking.IsNone
    /// The rows listed again, the chosen one still chosen: a switch turned with Enter, or a value
    /// come in, does not send the choice back to the best match.
    let selectedRow() =
        match list.SelectedItem with
        | null -> None
        | item -> scoped() |> Array.tryPick(fun (row,entry) -> if obj.ReferenceEquals(row,item) then Some entry.hwnd else None)
    let reapply() =
        keptRow <- selectedRow()
        try apply() finally keptRow <- None
    /// Takes the shortcut editor off its row and gives the keys back to the box.
    let endAssign() =
        match assigning with
        | Some(_,editor) ->
            assigning <- None
            list.Controls.Remove(editor)
            editor.Dispose()
            if not closed then input.Focus() |> ignore
        | None -> ()
    /// Closes, switching to the window chosen, if one was.
    /// The ticked value back, when another was shown and none chosen.
    let restorePreview() =
        if previewed then
            previewed <- false
            previewOptions |> List.tryPick(fun option -> option.undo) |> Option.iter(fun undo -> undo())
        previewOptions <- []
    let finishWith (chosen:IntPtr option) (afterHide:(unit -> unit) option) =
        // Switching away deactivates the box, which asks to close again: once is enough.
        if not closed then
            restorePreview()
            closed <- true
            endAssign()
            match afterHide,chosen,pickMany,marked with
            | Some run,_,_,_ ->
                // A queued group activation must start after the popup releases foreground.
                form.Hide()
                run()
            | None,Some _,Some choose,Some selected ->
                form.Hide()
                items |> Array.choose(fun (_,entry) -> if selected.Contains entry.hwnd then Some entry.hwnd else None) |> List.ofArray |> choose
            | None,Some hwnd,Some choose,None -> choose [hwnd]
            | None,_,_,_ -> chosen |> Option.iter(fun hwnd ->
                // A queued group activation must start after the popup releases foreground.
                form.Hide()
                pick hwnd)
            shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
            shadow <- None
            ended.Trigger()
            let close() =
                form.Hide()
                // Not inside the form's own Deactivate or key handler.
                let dispose() =
                    form.Dispose()
                    ImgHelper.disposeItems (Array.map fst items)
                    for KeyValue(_,rows) in pageItems do ImgHelper.disposeItems (Array.map fst rows)
                    ImgHelper.disposeItems choiceItems
                if form.IsHandleCreated then form.BeginInvoke(Action dispose) |> ignore else dispose()
            // Out of sight but still in front while its command ran: put away only once the command
            // has taken the foreground, or a moment on if it took none. Put away in front, it gave
            // the foreground to the window under it, and a command choosing another, as focusing
            // the next pane does, made Explorer windows hand it back and forth several times.
            if hiding && form.IsHandleCreated && WinUserApi.GetForegroundWindow()=form.Handle then
                let waited = Diagnostics.Stopwatch.StartNew()
                let timer = new Timer(Interval=15)
                timer.Tick.Add(fun _ ->
                    if WinUserApi.GetForegroundWindow()<>form.Handle || waited.ElapsedMilliseconds>400L then
                        timer.Stop()
                        timer.Dispose()
                        close())
                timer.Start()
            else close()
    let finish (chosen:IntPtr option) = finishWith chosen None
    /// The choices a command left take the rows' place, under its name, until one is chosen or
    /// Esc goes back.
    let choiceRows (options:CommandChoice list) =
        let themes = PaletteThemes.samples options
        let rows =
            options |> List.mapi(fun index option ->
                let paths = option.templateTargets |> List.map(fun item -> item.target) |> String.concat " · "
                let theme = option.shortcutKey |> Option.bind themes.TryFind
                let title,keywords,detail =
                    match theme with
                    | None -> option.label,paths,option.detail
                    | Some sample ->
                        let mode = tr (if sample.dark then Strings.Appearance.dark else Strings.Appearance.light)
                        sample.title,option.label+" "+mode,(if option.detail="✓" then "✓  " else "")+sample.section
                let entry = { TabSearch.create (IntPtr(index+1)) title keywords detail with recency=index }
                let item = TreeListItem(title,Values=[|"";detail|],Swatch=option.swatch)
                theme |> Option.iter(fun sample ->
                    themeRows.Add(item,sample)
                    item.Sample <- Some(Size(34,16),paintTheme item sample))
                let iconOf hwnd =
                    ThemedContextMenu.destinationIcon hwnd (fun () -> ImgHelper.knownWindowIcon (OS().windowFromHwnd hwnd))
                let icons =
                    if option.windows.IsEmpty then []
                    else option.windows |> Seq.choose iconOf |> MenuImages.distinctIcons (Dpi.scale list.IconSize)
                match icons with
                | [] when not option.templateTargets.IsEmpty ->
                    ApplicationNames.setTemplateIcons item (Dpi.scale list.IconSize) option.templateTargets
                | first::rest ->
                    item.Icon <- first
                    item.MoreIcons <- rest
                | [] -> if not option.windows.IsEmpty then item.Glyph <- GroupGlyph
                item,entry)
            |> Array.ofList
        for item,_ in rows do
            if not (isNull item.Icon) || not item.MoreIcons.IsEmpty then choiceItems.Add item |> ignore
        // An icon changed since shows the next time.
        match options |> List.collect(fun option -> option.windows) with
        | [] -> ()
        | windows -> ImgHelper.refreshWindowIcons windows
        let indexed = Array.ofList options
        let chosen (entry:TabSearchEntry) = indexed.[int entry.hwnd-1]
        rows,chosen
    /// Bind actions to the tag ID, independent of filtering and result order.
    let tagList (tags:(string * CommandChoice) list) =
        let rows,chosen = choiceRows (List.map snd tags)
        tags |> List.iteri(fun index (id,_) ->
            let item,_ = rows.[index]
            item.Tag <- id
            item.AlwaysShowActions <- true)
        [(tr Strings.Tags.manage.caption).TrimEnd('…'),rows,chosen,""]
    let push (caption:string) (options:CommandChoice list) =
        endAssign()
        backRows <- selectedRow()::backRows
        let rows,chosen = choiceRows options
        choices <- (caption,rows,chosen,input.Text)::choices
        restorePreview()
        previewOptions <- if options |> List.exists(fun option -> option.preview.IsSome) then options else []
        input.Text <- ""
        setPrompt()
        scopeLine.Invalidate()
        footer.Invalidate()
        // Opened on the value it has now, so moving from it shows the others.
        keptRow <- options |> List.tryFindIndex(fun option -> option.detail="✓") |> Option.map(fun index -> IntPtr(index+1))
        try apply() finally keptRow <- None
    /// The line under the value's box: what is accepted, or in the error colour why it was not.
    let showNote() =
        match asking with
        | Some(question,error) ->
            askNote.Text <- error |> Option.defaultValue question.hint
            askBox |> Option.iter(fun (_,text) -> text.AccessibleDescription <- askNote.Text)
            askNote.ForeColor <-
                if error.IsNone then palette.muted
                else palette.error
        | None -> ()
    /// Takes the value's box away and gives the keys back to the search.
    let endAsk() =
        // Detaching a focused field first can activate the WinForms parking
        // window and dismiss the palette on Esc. Dispose it while still owned.
        askBox |> Option.iter(fun (box,_) -> box.Dispose())
        askBox <- None
        colorBox <- None
        input.ReadOnly <- false
        askPanel.Visible <- false
    let pop() =
        asking <- None
        endAsk()
        restorePreview()
        if not closed then input.Focus() |> ignore
        match choices with
        | [_] when tagEditor.IsSome -> finish None
        | (_,previous,_,query)::rest ->
            // Refresh both the colour on the action page and its dot in the list.
            let mutable discard = []
            if tagEditor.IsSome then discard <- [previous]
            choices <-
                match tagEditor,tagSection,rest with
                | Some editor,_,[_] ->
                    tagSection <- Overview
                    tagList (editor.listTags())
                | Some editor,Members(id,_),(caption,old,_,before)::[root] ->
                    discard <- old::discard
                    let rows,chosen = choiceRows (editor.members id false)
                    [caption,rows,chosen,before;root]
                | Some editor,Properties id,(_,_,_,before)::[root] ->
                    match editor.properties id with
                    | Some(caption,options) ->
                        let rows,chosen = choiceRows options
                        [caption,rows,chosen,before;root]
                    | None -> [root]
                | _ -> rest
            let back = match backRows with row::more -> backRows <- more; row | [] -> None
            input.Text <- query
            // Back at the end of what was typed, to carry on typing.
            input.Select(query.Length,0)
            setPrompt()
            scopeLine.Invalidate()
            footer.Invalidate()
            keptRow <- back
            try apply() finally keptRow <- None
            discard |> List.iter releaseChoices
            if tagEditor.IsSome && not closed then
                if editingTag() then list.Focus() |> ignore else input.Focus() |> ignore
        | [] -> ()
    /// The choices listed again in place of those shown, the way back unchanged and the row
    /// where the chosen one was chosen; with none left, back to where they came from.
    let relist (options:CommandChoice list) =
        match choices with
        | (caption,_,_,query)::rest when not options.IsEmpty ->
            let at = selectedRow()
            let rows,chosen = choiceRows options
            choices <- (caption,rows,chosen,query)::rest
            keptRow <- at |> Option.map(fun hwnd -> IntPtr(min (int hwnd) options.Length))
            try apply() finally keptRow <- None
        | _ -> pop()
    let deleteTag (item:TreeListItem) =
        match tagEditor,choices,item.Tag with
        | Some editor,[_],(:? string as id) ->
            let at = list.Roots.IndexOf item
            let next = if at+1<list.Roots.Count then at+1 else at-1
            let neighbor = if next>=0 then Some list.Roots.[next].Tag else None
            editor.deleteTag id
            choices <- tagList (editor.listTags())
            keptRow <- scoped() |> Array.tryPick(fun (row,entry) ->
                if Some row.Tag=neighbor then Some entry.hwnd else None)
            try apply() finally keptRow <- None
            input.Focus() |> ignore
        | _ -> ()
    let openMembers (item:TreeListItem) =
        match tagEditor,item.Tag with
        | Some editor,(:? string as id) ->
            tagSection <- Members(id,item.Swatch)
            push item.Text (editor.members id false)
            input.Focus() |> ignore
        | _ -> ()
    let editTag (item:TreeListItem) =
        if not (isNull item) then
            match tagEditor,choices,item.Tag with
            | Some editor,[_],(:? string as id) ->
                editor.properties id |> Option.iter(fun (caption,options) ->
                    tagSection <- Properties id
                    list.SelectedItem <- item
                    push caption options
                    list.Focus() |> ignore)
            | _ -> ()
    let updateMember (item:TreeListItem) =
        match tagEditor,tagSection,choices with
        | Some editor,Members(id,_),(caption,rows,chosen,query)::rest ->
            rows |> Array.tryFind(fun (row,_) -> row=item) |> Option.iter(fun (_,entry) ->
                let adding = rest.Length=2
                let option = chosen entry
                let at = list.Roots.IndexOf item
                if adding then option.run() |> ignore
                else option.windows |> List.iter (editor.removeMember id)
                let next,pick = choiceRows (editor.members id adding)
                choices <- (caption,next,pick,query)::rest
                scopeLine.Invalidate()
                apply()
                releaseChoices rows
                if list.Roots.Count>0 && at>=0 then
                    list.SelectedItem <- list.Roots.[min at (list.Roots.Count-1)]
                    list.EnsureVisible list.SelectedItem
                input.Focus() |> ignore)
        | _ -> ()
    // Keep the same tag open across renaming, color changes and rule edits.
    let finishEdit() =
        match tagSection with
        | Properties _ when choices.Length>2 ->
            while not closed && choices.Length>2 do pop()
        | _ -> finish None
    let answer() =
        match asking,askBox with
        | Some(question,_),Some(_,text) ->
            let value = match colorBox with Some color -> color.Code | None -> text.Text.Trim()
            match question.accept value with
            | None when tagEditor.IsSome && tagSection=Overview ->
                pop()
                input.Clear()
                let name = WindowTags.name value
                list.Roots |> Seq.tryFind(fun row -> Some row.Text=name) |> Option.iter(fun row ->
                    list.SelectedItem <- row
                    openMembers row)
            | None -> finishEdit()
            | Some reason ->
                asking <- Some(question,Some reason)
                showNote()
        | _ -> ()
    /// A value to type: under the name of what asked, the settings pages' box holding the value
    /// it has now, selected, with what is accepted under it. Enter offers what is typed, Esc goes
    /// back, and the search is read only meanwhile.
    let ask (caption:string) (question:CommandQuestion) =
        push caption []
        asking <- Some(question,None)
        let frame,text =
            match question.kind with
            | NumberQuestion(low,high) ->
                let number = new SettingsNumberInput(Minimum=decimal low,Maximum=decimal high,Font=SettingsUi.defaultBodyFont())
                number.Value <- (match Decimal.TryParse question.value with | true,value -> value | _ -> decimal low)
                (number :> SettingsInputFrame),number.TextBox
            | TextQuestion ->
                let text = new TextBox(Font=SettingsUi.defaultBodyFont(),Text=question.value)
                (new SettingsTextInput(text,Width=Dpi.scale SettingsShapes.editorWidth) :> SettingsInputFrame),text
            | ColorQuestion dark ->
                let color = new LinkedColorInput("command-color",Font=SettingsUi.defaultBodyFont(),AccessibleName=question.prompt)
                color.ShowToken(dark,Theme.parseColorToken question.value |> Option.defaultValue (FixedColor Color.White))
                color.FitSource()
                color.TokenChanged.Add(fun token ->
                    color.FitSource()
                    if question.live then token |> Option.iter(fun value -> question.accept (Theme.formatColorToken value) |> ignore))
                colorBox <- Some color
                // Leaving the live tag picker for another window must not reclaim focus.
                color.PickerClosed.Add(fun e ->
                    if not closed && form.Visible then
                        let outside =
                            e.CloseReason=ToolStripDropDownCloseReason.AppFocusChange ||
                            (e.CloseReason=ToolStripDropDownCloseReason.AppClicked && not (form.Bounds.Contains(Control.MousePosition)))
                        if tagEditor.IsSome && outside then
                            form.BeginInvoke(Action(fun () -> if not closed && colorBox.IsSome then finish None)) |> ignore
                        else form.Activate())
                // One Esc goes back and one Enter takes the colour, as in the box, rather than the
                // first only closing the picker.
                // On the next turn: the box and its picker go with the value, not inside the
                // picker's own closing.
                color.PickerKey.Add(fun key ->
                    form.BeginInvoke(Action(fun () ->
                        if not closed then
                            if key=Keys.Escape then pop()
                            elif key=Keys.Enter then answer())) |> ignore)
                (color :> SettingsInputFrame),color.TextBox
        text.AccessibleName <- if String.IsNullOrWhiteSpace caption then question.prompt else caption
        frame.PlaceOn(palette.surface)
        // On the palette's surface, the field's own colour: outlined as the search box is.
        frame.Border <- SettingsSearchBox.Outline()
        text.ForeColor <- palette.text
        let gap = Dpi.scale 8
        frame.Location <- Point(Dpi.scale 4,gap)
        askNote.Bounds <- Rectangle(Dpi.scale 6,frame.Bottom+gap,max 1 (askPanel.ClientSize.Width-Dpi.scale 12),askNote.Font.Height*3)
        askNote.Anchor <- AnchorStyles.Left ||| AnchorStyles.Top ||| AnchorStyles.Right
        askPanel.Controls.Add(frame)
        if not (askPanel.Controls.Contains askNote) then askPanel.Controls.Add(askNote)
        askBox <- Some(frame,text)
        showNote()
        // After the number box's own handling, which keeps the value in range.
        text.KeyDown.Add(fun e ->
            match e.KeyCode with
            | Keys.Enter -> answer(); e.Handled <- true; e.SuppressKeyPress <- true
            | Keys.Escape -> pop(); e.Handled <- true; e.SuppressKeyPress <- true
            | _ -> ())
        // Typing again puts the hint back in place of why the last value was refused.
        text.TextChanged.Add(fun _ ->
            match asking with
            | Some(question,Some _) -> asking <- Some(question,None); showNote()
            | _ -> ()
            // Saved as typed or stepped with − and +, as the settings pages save: a value not yet
            // one is left alone, and Enter says why.
            match asking with
            | Some(question,_) when question.live && not (colorBox |> Option.exists(fun c -> c.Binding || c.SourceLabel<>"")) ->
                if (question.accept (text.Text.Trim())).IsNone && tagEditor.IsSome then
                    colorBox |> Option.iter(fun color -> color.RememberAcceptedCode())
            | _ -> ())
        input.ReadOnly <- true
        setPrompt()
        apply()
        askPanel.Visible <- true
        askPanel.BringToFront()
        text.Focus() |> ignore
        text.SelectAll()
        // A colour opens on its picker, as a click on its dot does on the settings pages.
        if form.Visible then colorBox |> Option.iter(fun color -> color.OpenPicker())
    /// On screen and in front, with the keys in the box.
    let present() =
        // Built while hidden, like the switcher's, so it cannot delay the first paint.
        if shadow.IsNone && not SystemInformation.HighContrast then shadow <- Some(new TaskSwitchShadow(form))
        if form.Opacity<1.0 then form.Opacity <- 1.0
        form.Show()
        form.Refresh()
        shadow |> Option.iter(fun item -> item.Show())
        OS().windowFromHwnd(form.Handle).setForegroundOrRestore(true)
        form.Activate()
        if editingTag() then list.Focus() |> ignore else input.Focus() |> ignore
    /// Out of sight while a command runs: one that puts up a box of its own, such as renaming a
    /// tab, would lose it to the palette going away after, so the palette goes only once the
    /// foreground has left it, see finish.
    let conceal() =
        hiding <- true
        shadow |> Option.iter(fun item -> (item :> IDisposable).Dispose())
        shadow <- None
        // See-through rather than hidden, so it stays in front: hidden, it gave the foreground to
        // the window under it, which the command then took away again at once.
        form.Opacity <- 0.0
    /// Runs a row's command with the palette out of the way; what it leaves to choose brings
    /// the palette back.
    let outcome caption (concealed:bool) (run:unit -> CommandOutcome) =
        if concealed then conceal()
        let back() = if concealed then hiding <- false; present()
        match (try run() with error -> back(); raise error) with
        | Done when editingTag() && choices.Length>2 -> back(); finishEdit()
        | Done -> finish None
        | Choose options ->
            back()
            push caption options
        | Ask question ->
            back()
            ask caption question
        | Stay ->
            back()
            reapply()
        | Again options ->
            back()
            relist options
    /// Records a key for the chosen row; set once that is defined, below.
    let mutable assignChosen = fun () -> ()
    let addTagOrWindow() =
        match tagEditor,tagSection,choices with
        | Some editor,Overview,[_] ->
            let create = editor.createTag
            outcome create.label false create.run
        | Some editor,Members(id,_),[(caption,_,_,_);_] ->
            push (caption+"   ·   "+tr Strings.TabMenu.addExisting) (editor.members id true)
            input.Focus() |> ignore
        | _ -> ()
    /// Enter or a click on a row: switches to the window, or runs the command and shows what it
    /// leaves to choose. A dimmed row does nothing.
    let selectWindow (target:TreeListItem) (keys:Keys) toggleFullRange =
        let hwnd = pickIds.Value.[target]
        let ctrl = keys.HasFlag Keys.Control
        let selected = defaultArg marked Set.empty
        let next =
            if keys.HasFlag Keys.Shift then
                let rows = list.Roots |> Seq.map(fun item -> pickIds.Value.[item]) |> Seq.toArray
                let a = rangeAnchor |> Option.bind(fun id -> Array.tryFindIndex ((=) id) rows) |> Option.defaultValue 0
                let b = Array.findIndex ((=) hwnd) rows
                rangeAnchor <- Some rows.[a]
                // Protected rows do not participate when toggling a complete range off.
                let range = Set.ofArray rows.[min a b..max a b] |> Set.filter(blocked >> not)
                if toggleFullRange && Set.isSubset range selected then Set.difference selected range
                else Set.union selected range
            else
                rangeAnchor <- Some hwnd
                if not ctrl then Set.singleton hwnd
                elif selected.Contains hwnd then selected.Remove hwnd else selected.Add hwnd
        let next = next |> Set.filter(blocked >> not)
        marked <- Some next
        list.RowSelection <- Some(fun row -> next.Contains(pickIds.Value.[row]))
        confirm |> Option.iter(fun button ->
            button.Visible <- true
            button.Enabled <- not next.IsEmpty)
        let hint = pickerHintText true
        footer.AccessibleName <- hint
        setFooterNote (Some(hint,false))
        updateSelectionNote()
        list.Invalidate()
    let browseTags (tag:WindowTag option) =
        tagScope <- match tag with Some tag -> WithinTag tag.tagId | None -> TagNames
        promotedRow <- None
        setPrompt()
        if input.TextLength=0 then apply() else input.Clear()
        if form.Visible then input.Focus() |> ignore
    let activate (target:TreeListItem) =
        if not closed && pickMany.IsSome && marked.IsSome then
            marked.Value |> Seq.tryHead |> Option.iter(fun hwnd -> finish (Some hwnd))
        elif not closed && not (isNull target) && not target.Dimmed && tagEditor.IsSome && choices.Length=1 then
            openMembers target
        elif not closed && not (isNull target) && not target.Dimmed && tagEditor.IsSome && choices.Length=3 && not (editingTag()) then
            updateMember target
        elif not closed && not (isNull target) && not target.Dimmed then
            scoped() |> Array.tryFind(fun (row,_) -> obj.ReferenceEquals(row,target)) |> Option.iter(fun (_,entry) ->
                match choices,page() with
                | (_,_,chosen,_)::_,_ ->
                    // Chosen: what was shown stays.
                    previewed <- false
                    previewOptions <- []
                    let option = chosen entry
                    outcome entry.title option.concealed option.run
                    if editingTag() && not closed && asking.IsNone then list.Focus() |> ignore
                | [],Some page when page.assignOnEnter entry ->
                    list.SelectedItem <- target
                    assignChosen()
                | [],Some page when page.hideOnChoose -> finishWith None (Some(fun () -> page.choose entry |> ignore))
                | [],Some page -> outcome entry.title (page.concealed entry) (fun () -> page.choose entry)
                | [],None ->
                    match tagQuery with
                    | TagSearch.Browse _ when isNull target.Parent -> list.SetExpanded(target,not target.Expanded)
                    | _ -> finish (Some entry.hwnd))
    /// Alt+Enter: the chosen row's shortcut is recorded in a box over the row, as on the
    /// Shortcuts page, taking a key another has; Esc or a click elsewhere leaves it as it was.
    let beginAssign() =
        if assigning.IsNone && not closed then
            let target = list.SelectedItem
            if not (isNull target) then
                scoped() |> Array.tryFind(fun (row,_) -> obj.ReferenceEquals(row,target))
                |> Option.bind(snd >> shortcutFor)
                |> Option.iter(fun assignment ->
                    // A size under the rows' text, as the shortcuts beside the names are.
                    let editor = new SettingsShortcutInput(Font=SettingsUi.font (UiFace.small (SettingsUi.defaultFamily())) 9.0f FontStyle.Regular,Shortcut=assignment.current,ForeColor=palette.text,InList=assignment.inList)
                    // On the chosen row: round its corners the row's highlight shows, not the
                    // list's surface, which showed as dark corners.
                    editor.PlaceOn(if SystemInformation.HighContrast then SystemColors.Highlight else palette.selection)
                    let place() =
                        match list.RowBounds target with
                        | Some bounds ->
                            let margin = Dpi.scale 6
                            editor.Bounds <- Rectangle(bounds.Right-editor.Width-margin,bounds.Top+Dpi.scale 4,editor.Width,bounds.Height-Dpi.scale 8)
                            editor.Visible <- true
                        | None -> editor.Visible <- false
                    assigning <- Some(target,editor)
                    list.Controls.Add(editor)
                    place()
                    editor.BringToFront()
                    editor.SizeChanged.Add(fun _ -> place())
                    // What the key met, at the footer's left rather than cut short in the box or over the rows.
                    editor.ShowsMessage <- false
                    let showNoteAs refused (text:string option) =
                        match text with
                        | Some text ->
                            // The key pressed, then what is wrong with it.
                            let key = SettingsShortcut.text editor.LastPressed
                            setFooterNote (Some((if key="" then text else tr (Strings.Shortcuts.keySays key text)),refused))
                        | None -> setFooterNote None
                    let showNote = showNoteAs true
                    editor.MessageChanged.Add(fun text -> showNoteAs editor.MessageIsError text)
                    // Where a key came from stays a while after the box has gone, so the list is free at once.
                    let lingering = ref false
                    editor.Disposed.Add(fun _ ->
                        if lingering.Value then
                            let shown = footerNote
                            let drop = new System.Windows.Forms.Timer(Interval=4000)
                            drop.Tick.Add(fun _ ->
                                drop.Stop()
                                drop.Dispose()
                                // Unless another note has taken its place since.
                                if not closed && obj.ReferenceEquals(footerNote,shown) then setFooterNote None)
                            drop.Start()
                        elif not closed then setFooterNote None)
                    // The box a moment longer, its key seen, then the row as it now is.
                    let leaveAfter (ms:int) (taken:string option) =
                        let pause = new System.Windows.Forms.Timer(Interval=ms)
                        pause.Tick.Add(fun _ ->
                            pause.Stop()
                            pause.Dispose()
                            if not closed then
                                taken |> Option.iter(fun text -> target.Suffix <- text)
                                list.Invalidate()
                                if assigning |> Option.exists(fun (_,current) -> obj.ReferenceEquals(current,editor)) then endAssign())
                        pause.Start()
                    let leaveSoon = leaveAfter 600
                    // Refused: said under the box, which listens again for another key.
                    let refuse previous reason =
                        editor.Shortcut <- previous
                        editor.StartRecording()
                        showNote (Some reason)
                    editor.Changed.Add(fun _ ->
                        let previous = assignment.current
                        let code = editor.Shortcut
                        match assignment.usedBy code with
                        // Pressed for this row, the key is meant for it: whatever had it gives it
                        // up, and the box says where it came from before it goes.
                        | Some holder ->
                            holder.release()
                            if assignment.set code then
                                // The rows show where the key now is at once, and the box goes; only
                                // the note stays, long enough to read where the key came from.
                                for page in pages do page.invalidateShortcuts()
                                reapply()
                                target.Suffix <- SettingsShortcut.text code
                                editor.Notice(tr (Strings.Shortcuts.takenFrom holder.name))
                                lingering.Value <- true
                                leaveAfter 1 (Some(SettingsShortcut.text code))
                            else
                                holder.restore()
                                refuse previous (tr Strings.Shortcuts.inUse)
                        | None when not (assignment.set code) -> refuse previous (tr Strings.Shortcuts.inUse)
                        // Seen taken in its box a moment, then beside the name, where a row's
                        // shortcut is shown; the page lists it afresh from now on.
                        | None ->
                            if not choices.IsEmpty then
                                for page in pages do page.invalidateShortcuts()
                            leaveSoon (Some(SettingsShortcut.text code)))
                    // The key it had already: nothing to change, so the box goes as after a key taken.
                    editor.Unchanged.Add(fun _ -> leaveSoon None)
                    // Esc while recording stops it in the box's own key handling; the key's release
                    // then leaves the box. A refusal's message stays until the next key.
                    editor.KeyUp.Add(fun e -> if e.KeyCode=Keys.Escape && not editor.IsRecording then endAssign())
                    editor.LostFocus.Add(fun _ -> if assigning |> Option.exists(fun (_,current) -> obj.ReferenceEquals(current,editor)) then endAssign())
                    editor.StartRecording())
    do assignChosen <- beginAssign
    let setScope target =
        if target<>scope && List.contains target scopes then
            endAssign()
            scope <- target
            tagScope <- WindowSearch
            if canSwitchScope && (target=GroupTabs || target=AllTabs) then
                settings |> Option.iter(fun api -> api.setValue("tabSearchScope",box(if target=AllTabs then "All" else "Group")))
            scopeLine.Invalidate()
            footer.Invalidate()
            setPrompt()
            apply()
    /// Tab goes round the scopes; Shift+Tab the other way. Not while a command's choices are up.
    let cycle delta =
        if choices.IsEmpty && scopes.Length>1 && tagQuery=TagSearch.Ordinary then
            let index = List.findIndex ((=) scope) scopes
            setScope scopes.[(index+delta+scopes.Length)%scopes.Length]
    let switchScope() = cycle 1
    let move delta = list.MoveSelection delta
    /// The lists' own keys, set in the palette, beside the arrows: which way one moves the choice.
    /// Checked before Tab goes round the scopes, as one may be Tab.
    let listStep (keyData:Keys) =
        let listKey name = settings |> Option.bind(fun api -> api.hotKey name) |> Option.defaultValue 0
        let pressed = SettingsShortcut.encode keyData
        if SettingsShortcut.isModifier (keyData &&& Keys.KeyCode) then None
        elif pressed=listKey "listNext" then Some 1
        elif pressed=listKey "listPrevious" then Some -1
        else None
    /// The box's keys, from typing or a host pressing them.
    let keyDown (e:KeyEventArgs) =
        let moveSelection delta =
            move delta
            if pickMany.IsSome && e.Shift && not (isNull list.SelectedItem) then selectWindow list.SelectedItem e.Modifiers false
        let handled =
            match e.KeyCode,listStep e.KeyData with
            | _,Some step -> move step; true
            | key,None ->
            match key with
            | Keys.Down -> moveSelection 1; true
            | Keys.Up -> moveSelection -1; true
            | Keys.PageDown -> move visibleRows; true
            | Keys.PageUp -> move -visibleRows; true
            | Keys.N when e.Control && tagEditor.IsSome && tagAdd.Value.Visible -> addTagOrWindow(); true
            | Keys.F2 when tagEditor.IsSome && choices.Length=1 -> editTag list.SelectedItem; true
            | Keys.Enter when e.Alt -> beginAssign(); true
            | Keys.Back when input.TextLength=0 && filteringTags() ->
                browseTags None
                true
            | Keys.Escape when filteringTags() ->
                browseTags None
                true
            | Keys.Enter when asking.IsSome -> answer(); true
            | Keys.Enter when explicitSelection && e.Control -> activate list.SelectedItem; true
            | Keys.Enter when explicitSelection && not e.Shift ->
                if not (isNull list.SelectedItem) && not list.SelectedItem.Dimmed then selectWindow list.SelectedItem Keys.Control true
                true
            | Keys.Enter when pickMany.IsSome && (e.Control || e.Shift) ->
                if not (isNull list.SelectedItem) then selectWindow list.SelectedItem e.Modifiers true
                true
            | Keys.Enter -> activate list.SelectedItem; true
            | Keys.Escape -> (if choices.IsEmpty then finish None else pop()); true
            | Keys.Back when input.Text="" && not choices.IsEmpty -> pop(); true
            // Ctrl+Backspace deletes the word before the caret, as in most of Windows.
            | Keys.Back when e.Control && not e.Alt ->
                let text,caret = TabSearch.deleteWordBefore input.Text input.SelectionStart input.SelectionLength
                input.Text <- text
                input.SelectionStart <- caret
                true
            // Ctrl+U clears what is typed, as a terminal's line does.
            | Keys.U when e.Control && not e.Alt && not e.Shift -> input.Clear(); true
            | Keys.Tab -> cycle (if e.Shift then -1 else 1); true
            | _ -> false
        if handled then
            e.Handled <- true
            // No beep for Enter and Esc in a single-line box.
            e.SuppressKeyPress <- true
    do
        input.HandleCreated.Add(fun _ -> setPrompt())
        input.TextChanged.Add(fun _ -> apply())
        // Tab would otherwise move the focus; here it goes round the scopes.
        input.PreviewKeyDown.Add(fun e -> if e.KeyCode=Keys.Tab then e.IsInputKey <- true)
        // Titles and blank space are passive. Only a scope or its Tab hint can switch pages.
        let pointed (point:Point) =
            if not choices.IsEmpty || scopes.Length<2 || tagQuery<>TagSearch.Ordinary then None else
            let placed,_,key = segments()
            match placed |> List.tryFind(fun (_,bounds) -> bounds.Contains point) with
            | Some(target,_) -> Some target
            | None when key |> Option.exists(fun cap -> cap.Contains point) ->
                let index = List.findIndex ((=) scope) scopes
                Some scopes.[(index+1)%scopes.Length]
            | None -> None
        scopeLine.MouseMove.Add(fun e ->
            let target = pointed e.Location
            scopeLine.Cursor <- if target.IsSome then Cursors.Hand else Cursors.Default
            if target<>hovered then
                hovered <- target
                scopeLine.Invalidate())
        scopeLine.MouseLeave.Add(fun _ ->
            scopeLine.Cursor <- Cursors.Default
            if hovered.IsSome then hovered <- None; scopeLine.Invalidate())
        let goBack() =
            if filteringTags() then keyDown (KeyEventArgs(Keys.Escape))
            elif not choices.IsEmpty then pop()
        scopeLine.Controls.Add backButton
        escapeButton.Left <- scopeLine.ClientSize.Width-escapeButton.Width-Dpi.scale 4
        scopeLine.Controls.Add escapeButton
        tagAdd |> Option.iter(fun button ->
            scopeLine.Controls.Add button
            button.Click.Add(fun _ -> addTagOrWindow()))
        backButton.Click.Add(fun _ -> goBack())
        escapeButton.Click.Add(fun _ -> goBack())
        scopeLine.MouseClick.Add(fun e ->
            if e.Button=MouseButtons.Left then
                pointed e.Location |> Option.iter(fun target ->
                    setScope target
                    input.Focus() |> ignore))
        input.KeyDown.Add(fun e -> keyDown e)
        // Clicking a row focuses the list; keep the keys working there and go back to typing.
        list.KeyDown.Add(fun e ->
            if tagEditor.IsSome && (e.KeyCode=Keys.F2 || (e.Control && e.KeyCode=Keys.N)) then keyDown e
            elif pickMany.IsSome && (e.KeyCode=Keys.Down || e.KeyCode=Keys.Up || e.KeyCode=Keys.Enter) then keyDown e
            elif e.KeyCode=Keys.Escape || (e.KeyCode=Keys.Enter && e.Alt) || (editingTag() && e.KeyCode=Keys.Back) then keyDown e)
        list.PreviewKeyDown.Add(fun e ->
            if e.KeyCode=Keys.Tab then
                e.IsInputKey <- true
                match listStep e.KeyData with
                | Some step -> move step
                | None -> cycle (if e.Shift then -1 else 1))
        list.KeyPress.Add(fun e ->
            if not (editingTag()) && not (Char.IsControl e.KeyChar) then
                input.Focus() |> ignore
                input.AppendText(string e.KeyChar)
                e.Handled <- true)
        if pickMany.IsNone then list.ItemActivated.Add activate
        confirm |> Option.iter(fun button -> button.Click.Add(fun _ -> activate list.SelectedItem))
        list.SelectionChanged.Add(fun _ -> footer.Invalidate())
        // A setting's value shown as the choice moves onto it with the keys; Esc puts it back.
        list.SelectionChanged.Add(fun _ ->
            if not selecting && not closed && asking.IsNone && not previewOptions.IsEmpty then
                match list.SelectedItem with
                | null -> ()
                | item ->
                    scoped() |> Array.tryPick(fun (row,entry) -> if obj.ReferenceEquals(row,item) then Some entry.hwnd else None)
                    |> Option.bind(fun hwnd -> List.tryItem (int hwnd-1) previewOptions)
                    |> Option.bind(fun option -> option.preview)
                    |> Option.iter(fun show -> show(); previewed <- true))
        // Only commit a button on release over the same row and glyph. A double
        // click must not also act on the row that just moved into its place.
        let mutable pressedAction = None
        if tagEditor.IsSome then
            list.MouseDown.Add(fun e -> pressedAction <- list.ActionAt e.Location)
        let clickRow (e:MouseEventArgs) =
            if e.Button=MouseButtons.Left && not closed && not(list.ExpanderAt e.Location) then
                let released = if tagEditor.IsSome then list.ActionAt e.Location else None
                match pressedAction,released with
                | Some pressed,Some(row,index) when pressed=(row,index) ->
                    match list.RowActions |> List.tryItem index with
                    | Some EditGlyph -> editTag row
                    | Some DeleteGlyph -> deleteTag row
                    | Some AddGlyph | Some RemoveGlyph -> updateMember row
                    | _ -> ()
                | None,None ->
                    list.ItemAt(e.Location) |> Option.iter(fun row ->
                        let keys = Control.ModifierKeys
                        if row.Dimmed then ()
                        elif pickMany.IsSome && (keys &&& (Keys.Control ||| Keys.Shift))<>Keys.None then selectWindow row keys true
                        elif marked.IsSome then selectWindow row Keys.Control true
                        else activate row)
                | _ -> ()
        list.MouseClick.Add clickRow
        // WinForms delivers the second rapid click through MouseDoubleClick.
        if pickMany.IsSome then list.MouseDoubleClick.Add clickRow
        // Going out of the way for a command is no closing.
        // The colour picker's popup takes the keys from the palette without leaving it.
        form.Deactivate.Add(fun _ ->
            let picking = colorBox |> Option.exists(fun color -> color.PickerOpen)
            if not hiding && not picking then finish None)
        match initialTags with
        | None -> apply()
        | Some tags ->
            choices <- tagList tags
            setPrompt()
            apply()

    /// Shown with its search, if one was set, all selected, so typing starts a new one.
    member _.Show() =
        present()
        input.SelectAll()
    member _.ShowTags(tag) =
        browseTags tag
        present()
    member _.IsTagSearch = tagQuery<>TagSearch.Ordinary
    /// Closes without switching.
    member _.Close() = finish None
    member _.Ended = ended.Publish
    member _.IsClosed = closed
    /// The typed search; setting it filters as typing does.
    member _.Query with get() = input.Text and set(value:string) = input.Text <- value
    /// The search typed on the scope's rows, under any command's choices: the one to offer again.
    member _.BaseQuery = match List.tryLast choices with Some(_,_,_,query) -> query | None -> input.Text
    member _.Scope = scope
    member _.HasScope target = List.contains target scopes
    /// Goes to a scope, as Tab does when it comes round to it.
    member _.SetScope target = setScope target
    /// Goes round the scopes, as Tab does.
    member _.SwitchScope() = switchScope()
    /// The rows the search shows, in order.
    member _.Results = list.VisibleItems |> Seq.map entryOf |> List.ofSeq
    /// The note at the footer's left on a key being set.
    member _.FooterNote = footerNote |> Option.map fst
    /// What each shown row has beside its name, and at its right end.
    member _.RowNotes = list.VisibleItems |> Seq.map(fun item -> item.Suffix,item.value 1) |> List.ofSeq
    /// How many icons precede each name, including a fallback glyph.
    member _.RowIcons = list.VisibleItems |> Seq.map(fun item -> if not (isNull item.Icon) then 1+item.MoreIcons.Length elif item.Glyph<>NoGlyph then 1 else 0) |> List.ofSeq
    /// Where each shown row's name starts.
    member _.RowNameLefts = list.Roots |> Seq.map list.NameLeft |> List.ofSeq
    member _.Selected =
        scoped() |> Array.tryFind(fun (item,_) -> obj.ReferenceEquals(item,list.SelectedItem)) |> Option.map snd
    /// The row chosen among the scope's own rows, under any choices a command left: what the box
    /// chooses again when it opens with the same search.
    member _.BaseRow = match List.tryLast backRows with Some row -> row | None -> selectedRow()
    /// Chooses the row for that entry, if it is listed; otherwise the best match stays chosen.
    member _.ChooseRow(hwnd:IntPtr) =
        keptRow <- Some hwnd
        try apply() finally keptRow <- None
    member _.SelectWindow(hwnd,keys) =
        list.Roots |> Seq.tryFind(fun row -> (entryOf row).hwnd=hwnd) |> Option.iter(fun row -> selectWindow row keys true)
    /// Promote the old default choice as well as an explicit remembered window.
    member _.SelectFirst(?preferred:IntPtr) =
        let visible hwnd = list.Roots |> Seq.exists(fun item -> (entryOf item).hwnd=hwnd)
        let target = preferred |> Option.filter visible |> Option.orElseWith selectedRow
        promotedRow <- target |> Option.map(fun hwnd -> input.Text,hwnd)
        keptRow <- target
        try apply() finally keptRow <- None
        if list.Roots.Count>0 then
            list.SelectedItem <- list.Roots.[0]
            list.EnsureVisible list.Roots.[0]
    member _.SelectNext() = move 1
    /// A key pressed in the box, as typing it would.
    member _.Press(keys:Keys) = keyDown (KeyEventArgs(keys))
    /// Switches to the chosen window, or runs the chosen row, as Enter does.
    member _.Accept() = activate list.SelectedItem
    /// Shows a command's choices, as a command chosen here does, under its name.
    member _.ShowChoices(caption:string, options:CommandChoice list) = push caption options
    /// How many choices deep the box is; 0 on a scope's rows.
    member _.Depth = choices.Length
    /// Whether the windows are among its scopes: the window search, rather than the command palette.
    member _.FixedGroup = fixedGroup
    member _.HasWindows = windows && tagEditor.IsNone
    /// The line under the box, with the scopes or the way back, takes room.
    member _.ScopeLineShown = scopeLine.Height>0
    /// Lists the rows again, for what came in after they were listed.
    member _.Refresh() = if not closed then reapply()
    member _.SearchBoxUnderlined = searchBox.Underlined
    /// Back from a command's choices, as Esc goes.
    member _.Back() = pop()
    /// Asks for a value, as a command chosen here does, under its name.
    member _.Ask(caption:string, question:CommandQuestion) = ask caption question
    /// Offers what is typed for the value asked, as Enter does.
    member _.Answer() = answer()
    /// What the box says under it: the hint, why a value was refused, or that nothing matches.
    member _.Message = if asking.IsSome then askNote.Text else currentEmpty input.Text
    /// Where the caret is in the search, and how much is selected after it.
    member _.Caret = input.SelectionStart+input.SelectionLength
    /// The value typed in the box asked for, as typed there.
    member _.Answered
        with get() = match askBox with Some(_,text) -> text.Text | None -> ""
        and set(value:string) = askBox |> Option.iter(fun (_,text) -> text.Text <- value)
    /// Whether the box a value is typed in is up, and of which kind.
    member _.AskBox = askBox |> Option.map fst
    /// Starts recording a shortcut for the chosen row, as Alt+Enter does.
    member _.BeginAssign() = beginAssign()
    /// The box recording a shortcut, while one is.
    member _.ShortcutEditor = assigning |> Option.map snd
    /// Whether the line under the rows offers Alt+Enter for the chosen row.
    member _.ShortcutOffered = canAssign()
