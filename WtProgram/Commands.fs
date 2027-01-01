namespace Bemo
open System
open Bemo.Win32

/// What running a command leaves to do: nothing, a choice among further steps, or, for a
/// setting turned on or off from the palette, the palette staying up to show it.
type CommandOutcome =
    | Done
    | Choose of CommandChoice list
    | Stay
    /// The same choices listed again in their place once one has done its part, as deleting a
    /// workspace leaves the others to delete; with none left, back to where they came from.
    | Again of CommandChoice list
    /// A value to type, such as a size.
    | Ask of CommandQuestion
/// What to type: its kind, which picks the box it is typed in; what is accepted, said beside the
/// box; the value it holds now; and taking what was typed: None when it is set, else why not.
and CommandQuestion = { kind:QuestionKind; prompt:string; value:string; hint:string; accept:string -> string option
                        /// Saved as it is typed, as the settings pages save, and seen at once.
                        live:bool }
and QuestionKind =
    /// A whole number in a range, typed in the settings pages' number box with its − and +.
    | NumberQuestion of low:int * high:int
    | TextQuestion
    /// Use the lightness of the target, which may differ from the settings page.
    | ColorQuestion of dark:bool
/// One further step: its name, a detail beside it, a colour to show for it where it is one,
/// and what choosing it does. A value that can be tried also says how to show it as the choice
/// moves onto it, and how to put back what there was if none is chosen.
and CommandChoice = { label:string; detail:string; swatch:Drawing.Color option
                      /// Only fixed values have their own key. A row number is local to this list.
                      shortcutKey:string option
                      /// Windows whose icons go before the name, side by side, as in the window search.
                      windows:IntPtr list
                      templateTargets:GroupTemplateItem list
                      run:unit -> CommandOutcome
                      preview:(unit -> unit) option; undo:(unit -> unit) option
                      /// Run with the palette out of the way, as one that may put up a box of its own
                      /// needs; off for one that lists its choices again, which would flash it.
                      concealed:bool }

type CommandCategory =
    | TabCommands
    | GroupCommands
    | SplitCommands
    | WorkspaceCommands
    | SettingsCommands
    | AppCommands

/// Commands specific to a tab also honor that app's shortcut preferences. Other
/// contextual commands only need a live target, a saved tag or an active focus session.
type CommandScope =
    | Everywhere
    | TabbedWindow
    | WhileEnabled

/// An action run by name: from the palette, by its shortcut, or from the command line. It is
/// given the window that was in front when it was asked for: the palette, in front itself by
/// then, remembers the one it opened over.
type Command = {
    /// Kebab-case; the settings catalog's id for a command the Shortcuts page lists.
    id:string
    text:SettingText
    category:CommandCategory
    scope:CommandScope
    /// The settings-file key its shortcut is kept under, for a command that can have one.
    shortcut:string option
    /// In the palette; off for one that only a key makes sense for.
    listed:bool
    /// Whether it can do anything for that window, such as a tab command with a tab in front.
    enabled:IntPtr -> bool
    /// What it is set to now for that window, as its choices name it; empty when it is not a setting.
    current:IntPtr -> string
    /// On or off for that window, for a command that turns something; None for any other.
    state:IntPtr -> bool option
    /// Only lists what to choose from when run, so the palette stays up for it.
    chooses:bool
    /// Names of the choices it offers, so searching for a choice finds the command too.
    choiceLabels:LocalizedText list
    run:IntPtr -> CommandOutcome }

/// Use the stored value so a different language or list order keeps the same binding.
module ChoiceShortcut =
    let key parent value = "choice:"+parent+":"+value

/// One return value per setting and owner. Only the shortcut that set the
/// current value can undo it. Selecting a different value starts a new pair.
type private ChoiceHistory<'a>() =
    let mutable previous : (string * 'a) option = None
    member _.Toggle(key,selected,current,apply,restore) =
        match selected,previous with
        | true,Some(last,value) when last=key ->
            previous <- None
            restore value
        | true,_ -> ()
        | false,_ ->
            previous <- Some(key,current)
            apply()

/// What a setting's row in the palette does, which its own shortcut does too: its values listed
/// to pick from, a value typed, a colour picked, or its page opened.
module SettingRows =
    /// A choice setting's values with what each is called, the alignment's after the tabs' side.
    let choiceLabels (item:SettingDefinition) =
        if item.id="tab-alignment" then SettingsCatalog.alignmentLabels (SettingsCatalog.tabPositionIsColumn (Services.settings.getValue "tabPosition" :?> string))
        else SettingsCatalog.choiceLabels item.id
    let choiceOptions (item:SettingDefinition) (values:string list) =
        List.zip values (choiceLabels item |> List.map tr)
    /// What a choice setting is set to now, by name.
    let choiceNow (item:SettingDefinition) key values =
        let current = Services.settings.getValue key :?> string
        choiceOptions item values |> List.tryFind(fun (value,_) -> value=current) |> Option.map snd |> Option.defaultValue ""
    /// Switching tabs by number as the Shortcuts page offers it: off, or Ctrl or Alt with 1–9,
    /// each with what choosing it sets.
    let numberKeyValues = ["off";"ctrl";"alt"]
    let numberKeyOptions() =
        let turn on (modifier:string option) = fun () ->
            modifier |> Option.iter(fun key -> Services.settings.setValue("numberHotKeyModifier",box key))
            Services.settings.setValue("enableCtrlNumberHotKey",box on)
        [ Strings.Settings.numberShortcutOff,turn false None
          Strings.Settings.numberShortcutWith (tr Strings.Settings.numberShortcutCtrl),turn true (Some "Ctrl")
          Strings.Settings.numberShortcutWith (tr Strings.Settings.numberShortcutAlt),turn true (Some "Alt") ]
    let numberKeysNow() =
        if not (Services.settings.getValue "enableCtrlNumberHotKey" :?> bool) then 0
        elif (Services.settings.getValue "numberHotKeyModifier" :?> string)="Alt" then 2 else 1
    let numberKeyLabel() = numberKeyOptions() |> List.item (numberKeysNow()) |> fst |> tr
    /// The Support page's settings file buttons, which the palette runs itself rather than open the page on.
    let runsInPlace = set ["settings-location";"settings-backup";"settings-reset"]
    let private colorField id = PaletteEditing.colorFields |> List.find(fun (key,_,_) -> key=id)
    /// A colour setting of the look in use, light or dark, as the Appearance page edits it.
    let colorNow id =
        let _,read,_ = colorField id
        read (PaletteEditing.activePalette (ThemeService.currentIsDark()) Services.settings.appearance)
    let hex (color:Drawing.Color) = sprintf "#%02X%02X%02X" color.R color.G color.B
    /// The tab colour presets' row, kept in the appearance rather than under a key of its own.
    let presetId = "palette-preset"
    /// The preset of the look in use, light or dark, by name; Custom for the user's own colours.
    let presetNow() =
        PaletteEditing.currentLabel (ThemeService.currentIsDark()) Services.settings.appearance
    /// A saved shortcut can still select or restore a retired preset.
    let presetChoices fromShortcut : CommandChoice list =
        let dark = ThemeService.currentIsDark()
        let s = Services.settings.appearance
        let now = PaletteEditing.selection dark s
        let themes =
            if fromShortcut then TabThemeBuiltins.retired @ ThemeRegistry.all()
            else ThemeRegistry.withCurrent now
        let selectedSide = ThemePresets.variantForProfile dark s
        // Preview from the original pair, keeping any layout changes made while the list was open.
        let restore = PaletteEditing.restoreSelection s
        let undo = Some(fun () -> Services.settings.updateAppearance restore)
        let entry key label chosen (color:Drawing.Color) change =
            let apply () = Services.settings.updateAppearance(restore >> change)
            { label=label; shortcutKey=Some(ChoiceShortcut.key presetId key); detail=(if chosen then "✓" else ""); swatch=Some(ThemePresets.previewColor dark color); templateTargets=[]; windows=[]
              run=(fun () -> apply(); Done); preview=Some apply; undo=undo; concealed=true }
        let variants id paired preferred selected label palette change =
            [ for side in (if paired then [preferred;not preferred] else [preferred]) do
                  let key = if side=preferred then id else ThemeRegistry.alternateKey id
                  let name = if paired then PaletteEditing.variantLabel side (label side) else label side
                  yield entry key name (selected && selectedSide=side) (palette side:TabPalette).tabNormalBgColor (change side) ]
        [ for theme in themes do
            yield! variants theme.id (ThemeRegistry.paired theme) (ThemeRegistry.availableSide dark theme) (now=Some theme.id)
                      (fun side -> PaletteEditing.presetLabel side s theme) (fun side -> PaletteEditing.presetPalette side s theme.id)
                      (fun side -> PaletteEditing.chooseVariant dark side theme.id)
          yield! variants ThemePresets.customKey true dark now.IsNone (fun _ -> tr Strings.Appearance.custom)
                    (fun side -> PaletteEditing.customForProfile side s) (PaletteEditing.chooseCustomVariant dark) ]
    /// A size typed in the box: a whole number in the setting's range.
    let askNumber (item:SettingDefinition) =
        let low,high = SettingsCatalog.range item.id
        Ask { kind=NumberQuestion(low,high)
              live=true
              prompt=tr (Strings.TabSearch.numberPrompt low high)
              value=string (Services.settings.getValue item.id :?> int)
              hint=tr (Strings.TabSearch.numberPrompt low high)
              accept=fun typed ->
                  match Int32.TryParse typed with
                  | true,value when value>=low && value<=high -> Services.settings.setValue(item.id,box value); None
                  | _ -> Some(tr (Strings.TabSearch.numberRefused low high)) }
    /// A text setting typed in the box, checked as the Shortcuts page checks it.
    let askText (item:SettingDefinition) key =
        Ask { kind=TextQuestion
              live=true
              prompt=tr item.text.caption
              value=Services.settings.getValue key :?> string
              hint=tr item.text.description
              accept=fun typed ->
                  match NumberLeaderKeys.tryNormalize typed with
                  | Some keys -> Services.settings.setValue(key,box keys); None
                  | None -> Some(tr Strings.Settings.invalidLeaderKeys) }
    /// Keep a colour linked even when the accent happens to equal the previous RGB.
    let askColor (item:SettingDefinition) =
        let dark = ThemeService.currentIsDark()
        let prefs = Services.settings.appearance
        Ask { kind=ColorQuestion(ThemePresets.variantForProfile dark prefs)
              live=true
              prompt=tr item.text.caption
              value=PaletteEditing.colorToken dark item.id prefs |> Theme.formatColorToken
              hint=tr item.text.description
              accept=fun typed ->
                  match Theme.parseColorToken (typed.Trim()) with
                  | Some token ->
                      Services.settings.updateAppearance(PaletteEditing.setColor dark item.id token)
                      None
                  | _ -> Some(tr Strings.TabSearch.colorRefused) }
    /// The id of the command that opens the setting's row, in kebab-case as every command's is,
    /// though some settings' own ids are not.
    let commandId (item:SettingDefinition) =
        "setting-"+System.Text.RegularExpressions.Regex.Replace(item.id,"(?<=[a-z0-9])([A-Z])","-$1").ToLowerInvariant()
    /// Whether the setting has a row a key can open: not one turned on or off, which has its own
    /// command; not a key, set where it is; and not the settings file's buttons, run in place.
    let takesKey (item:SettingDefinition) =
        match item.binding with
        | _ when item.id="switch-tabs-by-number" -> true
        | _ when item.id="number-shortcut" || runsInPlace.Contains item.id -> false
        | Shortcut _ | Toggle _ -> false
        | _ -> true
    let available (item:SettingDefinition) = item.id<>"freehandSimilarity" || MouseGestureRules.freehandActive()
    /// Choosing the row: what is listed, asked for or opened.
    let run (item:SettingDefinition) : CommandOutcome =
        match item.binding with
        | _ when not (available item) -> Stay
        | SystemPage uri ->
            try
                use launched = Diagnostics.Process.Start(Diagnostics.ProcessStartInfo(uri,UseShellExecute=true))
                ()
            with error -> Notice.error (tr item.text.caption) error.Message
            Done
        | _ when item.id="group-border-style" ->
            BorderEditor.showGlobal Services.settings Drawing.Rectangle.Empty
            Done
        | _ when item.id="switch-tabs-by-number" ->
            let now = numberKeysNow()
            let options = numberKeyOptions()
            Choose [ for index,(label,apply) in List.indexed options ->
                       { label=tr label; shortcutKey=Some(ChoiceShortcut.key item.id numberKeyValues.[index]); detail=(if index=now then "✓" else ""); swatch=None; templateTargets=[]; windows=[]
                         run=(fun () -> apply(); Done); preview=Some apply; undo=Some(snd options.[now]); concealed=true } ]
        // Its values to pick from, the one it has now ticked.
        | Choice(key,values,_) ->
            let current = Services.settings.getValue key :?> string
            Choose [ for value,label in choiceOptions item values ->
                       { label=label; shortcutKey=Some(ChoiceShortcut.key item.id value); detail=(if value=current then "✓" else ""); swatch=None; templateTargets=[]; windows=[]
                         run=(fun () -> Services.settings.setValue(key,box value); Done)
                         // Shown as the choice moves, but for the language, which builds the app's text again.
                         preview=(if key="language" then None else Some(fun () -> Services.settings.setValue(key,box value)))
                         undo=(if key="language" then None else Some(fun () -> Services.settings.setValue(key,box current)))
                         // Alt+Tab must see the application immediately, before the palette's delayed hide.
                         concealed=(key<>"switcherStyle") } ]
        | _ when item.id=presetId -> Choose(presetChoices false)
        | Number _ -> askNumber item
        | Text(key,_) when key="numberLeaderKeys" -> askText item key
        | Colour -> askColor item
        | _ -> Services.managerView.showSetting item.id; Done

type IWindowSwitcher =
    abstract member OpenForMouse : unit -> unit

type TabThemeAction =
    | BrowseThemes | NewTheme | EditTheme | DuplicateTheme | SaveThemeAs | ImportThemeFile | PasteTheme
    | CopyTheme | ExportTheme | OpenThemesFolder | ReloadThemes | DeleteTheme | RestoreBuiltinTheme

type ITabThemeActions =
    abstract member Run : TabThemeAction -> unit

module TabThemeActions =
    let entries =
        [ "browse-tab-themes",Strings.Themes.browse,BrowseThemes
          "new-tab-theme",Strings.Themes.newTheme,NewTheme
          "edit-tab-theme",Strings.Themes.edit,EditTheme
          "duplicate-tab-theme",Strings.Themes.duplicate,DuplicateTheme
          "save-tab-theme-as",Strings.Themes.saveAs,SaveThemeAs
          "import-tab-theme",Strings.Themes.importFile,ImportThemeFile
          "paste-tab-theme",Strings.Themes.paste,PasteTheme
          "copy-tab-theme",Strings.Themes.copy,CopyTheme
          "export-tab-theme",Strings.Themes.exportFile,ExportTheme
          "open-tab-themes-folder",Strings.Themes.folder,OpenThemesFolder
          "reload-tab-themes",Strings.Themes.reload,ReloadThemes
          "delete-tab-theme",Strings.Themes.remove,DeleteTheme
          "restore-builtin-theme",Strings.Themes.restoreBuiltin,RestoreBuiltinTheme ]

/// Every command, in the order the palette lists them within a category. Each runs on the main
/// thread and reaches the groups through the dispatched services, as the hotkeys always did.
module Commands =
    let private groupOf (hwnd:IntPtr) = Services.desktop.groups.tryFind(fun group -> group.windows.contains((=)hwnd))
    let private hasGroup hwnd = (groupOf hwnd).IsSome
    let private hasSplit hwnd =
        groupOf hwnd |> Option.exists(function :? GroupInfo as info -> info.group.hasSplitView | _ -> false)
    /// A tab among others: a group of one has no next tab, nothing to sort or move along. A window
    /// hidden or destroyed no longer counts, though the group keeps it until discovery lets it go.
    let private severalWindows (group:IGroup) =
        group.windows.list |> List.filter(fun other -> WinUserApi.IsWindow other && WinUserApi.IsWindowVisible other) |> List.length>1
    let private hasOtherTabs hwnd = groupOf hwnd |> Option.exists severalWindows
    let private hasOtherVisibleTabs hwnd =
        groupOf hwnd |> Option.exists(function
            | :? GroupInfo as info when info.hasOnlyFoldedStack -> false
            | group -> severalWindows group)
    let private always (_:IntPtr) = true
    let private onGroup (action:IGroup -> unit) hwnd = groupOf hwnd |> Option.iter action
    let private finished action = fun hwnd -> action hwnd; Done
    /// A tab, group or split command does something only for a window with tabs; the rest run anywhere.
    let private categoryScope category =
        match category with
        | TabCommands | GroupCommands | SplitCommands -> TabbedWindow
        | WorkspaceCommands | SettingsCommands | AppCommands -> Everywhere
    /// A command the Shortcuts page lists: its text and shortcut key are the catalog's.
    let private fromCatalog id category enabled action =
        let item = SettingsCatalog.find id
        { id=id; text=item.text; category=category; scope=categoryScope category
          shortcut=(match item.binding with Shortcut(key,_) -> Some key | _ -> None)
          listed=true; enabled=enabled; current=(fun _ -> ""); state=(fun _ -> None); chooses=false; choiceLabels=[]; run=finished action }
    /// A command of its own, its shortcut kept under its id; unbound until the user picks a key.
    let private plain id text category enabled action =
        { id=id; text=text; category=category; scope=categoryScope category; shortcut=Some id; listed=true; enabled=enabled; current=(fun _ -> ""); state=(fun _ -> None); chooses=false; choiceLabels=[]; run=finished action }
    /// A command that leaves a choice: what it offers for the window, each doing its part.
    let private choosing id text category enabled (options:IntPtr -> CommandChoice list) =
        { id=id; text=text; category=category; scope=categoryScope category; shortcut=Some id; listed=true; enabled=enabled; current=(fun _ -> ""); state=(fun _ -> None); chooses=true; choiceLabels=[]; run=fun hwnd -> Choose(options hwnd) }
    let private choice label detail action = { label=label; shortcutKey=None; detail=detail; swatch=None; templateTargets=[]; windows=[]; run=(fun () -> action(); Done); preview=None; undo=None; concealed=true }
    let private keyed key (item:CommandChoice) = { item with shortcutKey=Some key }
    let private templateChoice template action =
        let names,targets = GroupTemplates.summary template
        { choice template.name names action with templateTargets=targets }
    /// What an edge or corner can be set to from the palette, and how an action is said: filled
    /// in once the commands are all known, as the list offers them.
    let private triggerTargets : (unit -> (string * GestureAction) list) ref = ref (fun () -> [])
    let private triggerText : (GestureAction -> string) ref = ref (fun _ -> "")
    let private triggersNow() = Services.settings.getValue "mouseTriggers" :?> MouseTriggerTable
    let private both (a:LocalizedText) (b:LocalizedText) =
        LocalizedText.dynamic (fun code -> a.forLanguage code + " · " + b.forLanguage code)
    /// Each edge input, then each corner: its id, its name, what it holds and how
    /// to set it, as the Mouse Gestures page has them.
    let screenTriggerSettings =
        let edges =
            [ EdgeTop,Strings.MouseGestures.edgeTop; EdgeBottom,Strings.MouseGestures.edgeBottom
              EdgeLeft,Strings.MouseGestures.edgeLeft; EdgeRight,Strings.MouseGestures.edgeRight ]
        let corners =
            [ CornerTopLeft,Strings.MouseGestures.cornerTopLeft; CornerTopRight,Strings.MouseGestures.cornerTopRight
              CornerBottomLeft,Strings.MouseGestures.cornerBottomLeft; CornerBottomRight,Strings.MouseGestures.cornerBottomRight ]
        [ for edge,name in edges do
            for input,caption in [ScrollUp,Strings.MouseGestures.scrollUp; ScrollDown,Strings.MouseGestures.scrollDown; MiddleClick,Strings.MouseGestures.middleClick] do
                let text = { Strings.Settings.screenEdge with caption=both name caption }
                let slot = EdgeInput(edge,input)
                yield MouseTriggers.slotId slot,text,slot
          for corner,name in corners do
            let text = { Strings.Settings.hotCorners with caption=name }
            let slot = HotCorner corner
            yield MouseTriggers.slotId slot,text,slot
          let middle = { Strings.Settings.screenEdge with
                            caption=both Strings.MouseGestures.everywhere Strings.MouseGestures.middleClick
                            description=Strings.MouseGestures.globalMiddleHint }
          yield MouseTriggers.slotId GlobalMiddleClick,middle,GlobalMiddleClick ]
    let private triggerOptions id title (read:MouseTriggerTable -> GestureAction option) write =
        let now = read (triggersNow())
        let save next = Services.settings.setValue("mouseTriggers",box (write (triggersNow()) next))
        keyed (ChoiceShortcut.key id "none") (choice (tr Strings.MouseGestures.noAction) (if now.IsNone then "✓" else "") (fun () -> save None))
        :: [ for label,action in triggerTargets.Value() do
                 let item = choice label (if now=Some action then "✓" else "") (fun () -> save (Some action))
                 match action with
                 | GestureCommand target when not (target.StartsWith("custom:",StringComparison.Ordinal)) ->
                     yield keyed (ChoiceShortcut.key id target) item
                 | _ -> yield item
             yield choice (tr Strings.Common.edit) "" (fun () ->
                 Services.managerView.editGestureAction title (read (triggersNow())) save) ]
    /// The group's side, alignment and auto-hide mode as last read, and reading them again once a
    /// command has changed one, so the palette shows the value now the next time.
    let private shownChoices hwnd =
        groupOf hwnd |> Option.bind(fun group -> match group with :? GroupInfo as info -> info.shownChoices | _ -> None)
    let private readAgain (group:IGroup) = match group with :? GroupInfo as info -> info.readShownChoices ignore | _ -> ()
    let private groupDefaults =
        let key = ChoiceShortcut.key "group-defaults"
        let individual =
            [ key "position", Strings.Settings.tabPosition.caption, UseGlobalDock, (fun (s:GroupChoicesShown) -> s.inheritDock)
              key "alignment", Strings.Settings.tabAlignment.caption, UseGlobalAlignment, (fun s -> s.inheritAlignment)
              key "auto-hide", Strings.Settings.autoHide.caption, UseGlobalAutoHide, (fun s -> s.autoHide.IsNone)
              key "icons", Strings.TabMenu.showIconsOnly, UseGlobalIcons, (fun s -> s.inheritIcons)
              key "width", Strings.Settings.tabColumnWidth.caption, UseGlobalWidth, (fun s -> s.inheritWidth)
              key "taskbar", Strings.TabMenu.combineTaskbarIcons, UseGlobalTaskbar, (fun s -> s.inheritTaskbar)
              "group-border-inherit", Strings.TabMenu.groupBorder, UseGlobalBorder, (fun s -> s.followsGlobalBorder)
              key "stacking", Strings.TabMenu.stackByApp, UseGlobalStacking, (fun s -> s.stackByApp.IsNone)
              key "inactive-off-screen", Strings.TabMenu.transparentMode, UseGlobalInactiveOffScreen,
                  (fun s -> s.transparentMode=(Services.settings.getValue "keepInactiveOffScreen" :?> bool)) ]
        // Changing the taskbar can rebuild the group, so apply it last.
        let all = individual |> List.map (fun (_,_,command,_) -> command) |> List.sortBy (function UseGlobalTaskbar -> 1 | _ -> 0)
        [ for id,label,command,inherits in individual do yield id,label,[command],inherits
          yield key "all",Strings.Commands.restoreAllGroupDefaults,all,(fun _ -> false) ]
    let private applyGroupDefaults commands = onGroup (fun g -> List.iter g.run commands; readAgain g)
    let private globalLabel shown label command =
        let setting id =
            match (SettingsCatalog.find id).binding with
            | Choice(key,values,_) ->
                let current = Services.settings.getValue key :?> string
                let labels =
                    if id="tab-alignment" then
                        let vertical = shown |> Option.exists(fun (s:GroupChoicesShown) -> s.dock=TabDockLeft || s.dock=TabDockRight)
                        SettingsCatalog.alignmentLabels vertical
                    else SettingsCatalog.choiceLabels id
                List.zip values labels |> List.tryPick(fun (value,text) -> if value=current then Some text else None)
            | _ -> None
        let toggle key = Some(if Services.settings.getValue key :?> bool then Strings.TabSearch.on else Strings.TabSearch.off)
        let value =
            match command with
            | UseGlobalDock -> setting "tab-position"
            | UseGlobalAlignment -> setting "tab-alignment"
            | UseGlobalAutoHide -> setting "auto-hide-tabs"
            | UseGlobalIcons -> toggle "showIconsOnly"
            | UseGlobalInactiveOffScreen -> toggle "keepInactiveOffScreen"
            | UseGlobalStacking -> setting "tab-stacking"
            | UseGlobalWidth -> Some(Strings.TabMenu.borderPixels (Services.settings.getValue "tabColumnWidth" :?> int))
            | UseGlobalTaskbar -> toggle "combineIconsInTaskbar"
            | UseGlobalBorder -> toggle "showGroupBorders"
            | _ -> None
        value |> Option.map (Strings.TabMenu.withValue label) |> Option.defaultValue label |> tr
    let private resetGroupChoices hwnd =
        let shown = shownChoices hwnd
        [ for id,label,commands,inherits in groupDefaults ->
            let text = match commands with [command] -> globalLabel shown label command | _ -> tr label
            keyed id (choice text (if Option.exists inherits shown then "✓" else "") (fun () -> applyGroupDefaults commands hwnd)) ]
    let private windowBehavior id text command (selected:GroupChoicesShown -> bool) =
        let enabled hwnd = groupOf hwnd |> Option.exists(function :? GroupInfo as info -> info.group.canChangeWindowBehavior | _ -> false)
        { plain id text GroupCommands enabled (onGroup(fun g ->
              match g with
              | :? GroupInfo as info when info.group.canChangeWindowBehavior ->
                  g.run command
                  readAgain g
              | _ -> ()))
          with state=fun hwnd -> if hasGroup hwnd then Some(shownChoices hwnd |> Option.exists selected) else None }
    /// A group setting's choices, the one it has now ticked as a setting's are, and its name now.
    /// `now`: the group's own value, or none when no option is its value.
    let private groupChoice key (options:(LocalizedText * 'value) list) (now:GroupChoicesShown -> 'value option) (set:'value -> GroupCommand) =
        let current hwnd =
            shownChoices hwnd |> Option.bind now |> Option.bind(fun current -> options |> List.tryFind(fun (_,value) -> value=current))
            |> Option.map(fun (text,_) -> tr text) |> Option.defaultValue ""
        let options hwnd =
            let ticked = current hwnd
            let apply value = fun () -> onGroup (fun g -> g.run(set value); readAgain g) hwnd
            // Tried only once the group's own value is known, to be put back.
            let before = shownChoices hwnd |> Option.bind now
            [ for text,value in options ->
                { choice (tr text) (if tr text=ticked then "✓" else "") (apply value)
                    with shortcutKey=Some(key value); preview=before |> Option.map(fun _ -> apply value); undo=before |> Option.map apply } ]
        current,options
    let private positions = [Strings.TabMenu.top,TabDockTop; Strings.TabMenu.bottom,TabDockBottom; Strings.Common.left,TabDockLeft; Strings.Common.right,TabDockRight]
    let private horizontalAlignments = [Strings.Common.left,TabLeft; Strings.Common.center,TabCenter; Strings.Common.right,TabRight]
    let private verticalAlignments = [Strings.Common.top,TabLeft; Strings.Common.center,TabCenter; Strings.Common.bottom,TabRight]
    let private autoHides = [Strings.Common.never,"Never"; Strings.Common.whenMaximized,"Maximized"; Strings.Common.always,"Always"]
    let private groupKey id value = ChoiceShortcut.key id (string value)
    let private borderColorKey value =
        ChoiceShortcut.key "group-border-color" (value |> Option.map Theme.formatTabColor |> Option.defaultValue "auto")
    let private withGlobalChoice inherits command (current,options) =
        let items hwnd =
            let shown = shownChoices hwnd
            let inherited = shown |> Option.exists inherits
            let reset() = onGroup (fun g -> g.run command; readAgain g) hwnd
            let items = options hwnd |> List.map(fun item ->
                if inherited then {item with undo=Some reset; detail=""} else item)
            items @ [choice (globalLabel shown Strings.TabMenu.useGlobalBorder command) (if inherited then "✓" else "") reset]
        current,items
    let private positionChoice =
        groupChoice (groupKey "group-tab-position") positions (fun shown -> Some shown.dock) SetTabDock
        |> withGlobalChoice (fun shown -> shown.inheritDock) UseGlobalDock
    let private borderChoice key choices field command =
        let current,options = groupChoice key choices (fun shown -> Some(field shown.border)) command
        let items hwnd =
            let items = options hwnd
            if shownChoices hwnd |> Option.exists(fun s -> s.followsGlobalBorder) then
                let restore() = onGroup (fun g -> g.run UseGlobalBorder; readAgain g) hwnd
                items |> List.map(fun item -> {item with undo=Some restore})
            else items
        current,items
    let private borderWidthChoice = borderChoice (groupKey "group-border-width") GroupBorder.widths (fun style -> style.width) SetGroupBorderWidth
    let private borderRadiusChoice = borderChoice (groupKey "group-border-radius") GroupBorder.radii (fun style -> style.radius) SetGroupBorderRadius
    let private borderOpacityChoice = borderChoice (groupKey "group-border-opacity") GroupBorder.opacities (fun style -> style.opacity) SetGroupBorderOpacity
    let private borderColorChoice = borderChoice borderColorKey GroupBorder.colors (fun style -> style.color) SetGroupBorderColor
    let private borderColorNow hwnd =
        match shownChoices hwnd |> Option.bind(fun s -> s.border.color) with
        | Some(CustomColor _ as c) -> Theme.formatTabColor c
        | _ -> fst borderColorChoice hwnd
    let private borderColors hwnd =
        let dark = Theme.darkBar (ThemeService.currentAppearance().tabNormalBgColor)
        let initial =
            shownChoices hwnd |> Option.bind(fun s -> s.border.color)
            |> Option.map (Theme.colorToken dark)
            |> Option.defaultValue (FixedColor (SettingsColors.current()).accent)
        let custom = tr Strings.TabMenu.borderHex
        snd borderColorChoice hwnd @
            [{ choice custom "" ignore with
                run=fun () ->
                    Ask { kind=ColorQuestion dark; live=false; prompt=custom; value=Theme.formatColorToken initial
                          hint=tr Strings.Commands.borderColor.description
                          accept=fun text ->
                              match Theme.parseColorToken (text.Trim()) with
                              | None -> Some(tr Strings.TabSearch.colorRefused)
                              | Some c ->
                                  onGroup (fun g -> g.run(SetGroupBorderColor(Some(Theme.colorChoice c))); readAgain g) hwnd
                                  None } }]
    /// A row dragged to a place of its own is on no alignment.
    let private alignmentChoice =
        let key = groupKey "group-tab-alignment"
        let optionsFor hwnd =
            let vertical = shownChoices hwnd |> Option.exists(fun shown -> shown.dock=TabDockLeft || shown.dock=TabDockRight)
            if vertical then verticalAlignments else horizontalAlignments
        let current hwnd =
            shownChoices hwnd |> Option.bind(fun shown -> if shown.placed then None else Some shown.alignment)
            |> Option.bind(fun value -> optionsFor hwnd |> List.tryFind(fun (_,each) -> each=value))
            |> Option.map(fun (text,_) -> tr text) |> Option.defaultValue ""
        let options hwnd =
            let ticked = current hwnd
            let apply value = fun () -> onGroup (fun g -> g.run(SetTabAlignment value); readAgain g) hwnd
            let before = shownChoices hwnd |> Option.bind(fun shown -> if shown.placed then None else Some shown.alignment)
            [ for text,value in optionsFor hwnd ->
                { choice (tr text) (if tr text=ticked then "✓" else "") (apply value)
                    with shortcutKey=Some(key value); preview=before |> Option.map(fun _ -> apply value); undo=before |> Option.map apply } ]
        withGlobalChoice (fun shown -> shown.inheritAlignment) UseGlobalAlignment (current,options)
    /// A group following the setting shows the setting's mode.
    let private autoHideChoice =
        groupChoice (groupKey "group-auto-hide") autoHides (fun shown -> Some(shown.autoHide |> Option.defaultWith(fun () -> Services.settings.getValue "autoHideMode" :?> string))) SetAutoHide
        |> withGlobalChoice (fun shown -> shown.autoHide.IsNone) UseGlobalAutoHide
    /// A colour of the tab palette, as it shows on the bars of the current look.
    let private tabColour index =
        Theme.tabColor (Theme.darkBar (ThemeService.currentAppearance().tabNormalBgColor)) (PaletteColor index)
    let private onTab (action:IGroup -> IntPtr -> unit) hwnd = groupOf hwnd |> Option.iter(fun group -> action group hwnd)
    let private isShellWindow (hwnd:IntPtr) =
        try List.contains (OS().windowFromHwnd(hwnd).className) ["Shell_TrayWnd";"Shell_SecondaryTrayWnd";"Progman";"WorkerW"] with _ -> true
    let private canManageWindow (hwnd:IntPtr) = hwnd<>IntPtr.Zero && WinUserApi.IsWindow hwnd && not (isShellWindow hwnd)
    let private canResizeWindow (hwnd:IntPtr) =
        canManageWindow hwnd &&
        ((WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_STYLE).ToInt64() &&& int64 WindowsStyles.WS_THICKFRAME)<>0L)
    let private canMaximizeWindow (hwnd:IntPtr) =
        canManageWindow hwnd &&
        (OS().windowFromHwnd(hwnd).isMaximized ||
         ((WinUserApi.GetWindowLong(hwnd,WindowLongFieldOffset.GWL_STYLE).ToInt64() &&& int64 WindowsStyles.WS_MAXIMIZEBOX)<>0L))
    let private windowIdentity hwnd =
        let mutable pid = 0
        let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
        pid,tid
    /// Keep restore, move and maximize in order for each HWND, even when its thread is busy.
    let private placements = WindowPlacementQueue(fun _ place current -> place current)
    let private placeWindow hwnd place =
        let identity = windowIdentity hwnd
        if snd identity<>0 then
            let owner = obj()
            placements.claim(owner,hwnd)
            placements.submit(owner,hwnd,fun current ->
                let valid() = current() && windowIdentity hwnd=identity
                try
                    if valid() then place valid
                finally placements.release(owner,hwnd))

    /// Places a window so its visible frame (excluding invisible DWM resize borders) matches `target`.
    let private placeVisible (hwnd:IntPtr) (target:Drawing.Rectangle) =
        let window = OS().windowFromHwnd hwnd
        let bounds,visible = window.bounds,window.visibleBounds
        let padL = max 0 (visible.x-bounds.x)
        let padT = max 0 (visible.y-bounds.y)
        let padR = max 0 (bounds.right-visible.right)
        let padB = max 0 (bounds.bottom-visible.bottom)
        WinUserApi.SetWindowPos(hwnd,IntPtr.Zero,target.X-padL,target.Y-padT,target.Width+padL+padR,target.Height+padT+padB,
            SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
    let private snapWindowHalf (rightHalf:bool) (hwnd:IntPtr) =
        if canResizeWindow hwnd then
            let area = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea
            let leftWidth = area.Width / 2
            let target =
                if rightHalf then Drawing.Rectangle(area.Left+leftWidth,area.Top,area.Width-leftWidth,area.Height)
                else Drawing.Rectangle(area.Left,area.Top,leftWidth,area.Height)
            placeWindow hwnd (fun valid ->
                let window = OS().windowFromHwnd hwnd
                if window.isMaximized || window.isMinimized then
                    WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_RESTORE) |> ignore
                if valid() then placeVisible hwnd target)
    let private moveWindowNextMonitor (hwnd:IntPtr) =
        let screens = System.Windows.Forms.Screen.AllScreens
        if canManageWindow hwnd && screens.Length>1 then
            let window = OS().windowFromHwnd hwnd
            let current = System.Windows.Forms.Screen.FromHandle(hwnd)
            let index = screens |> Array.tryFindIndex(fun s -> s.DeviceName=current.DeviceName) |> Option.defaultValue 0
            let next = screens.[(index+1) % screens.Length]
            let wasMaximized = window.isMaximized
            placeWindow hwnd (fun valid ->
                if wasMaximized || window.isMinimized then
                    WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_RESTORE) |> ignore
                let visible = window.visibleBounds
                // After SW_RESTORE, a window maximized on another monitor returns to its restore monitor:
                // compute the relative offset against the screen `visible` actually sits on now.
                let src = (System.Windows.Forms.Screen.FromRectangle(Drawing.Rectangle(visible.x,visible.y,max 1 visible.width,max 1 visible.height))).WorkingArea
                let dst = next.WorkingArea
                let w = min visible.width dst.Width
                let h = min visible.height dst.Height
                let x = max dst.Left (min (dst.Right-w) (dst.Left+(visible.x-src.Left)))
                let y = max dst.Top (min (dst.Bottom-h) (dst.Top+(visible.y-src.Top)))
                if valid() then placeVisible hwnd (Drawing.Rectangle(x,y,w,h))
                if wasMaximized && valid() then
                    WinUserApi.ShowWindow(hwnd,ShowWindowCommands.SW_SHOWMAXIMIZED) |> ignore)
    let private hasMultipleMonitors hwnd = canManageWindow hwnd && System.Windows.Forms.Screen.AllScreens.Length>1
    let private processPath (hwnd:IntPtr) = try OS().windowFromHwnd(hwnd).pid.processPath with _ -> ""
    let private hasApp hwnd = hwnd<>IntPtr.Zero && processPath hwnd<>""
    /// A group still at work, not one on its way out.
    let private live (group:IGroup) = match group with :? GroupInfo as info -> not info.isExited && not info.isRetiring | _ -> true
    /// The windows of the app in front that are in other groups, each with its group.
    let private appWindowsElsewhere (hwnd:IntPtr) =
        match groupOf hwnd with
        | Some current when hasApp hwnd ->
            let path = processPath hwnd
            Services.desktop.groups.list
            |> List.filter(fun group -> not (obj.ReferenceEquals(group,current)) && live group)
            |> List.collect(fun group ->
                group.windows.list |> List.filter(fun other -> processPath other=path) |> List.map(fun other -> group,other))
        | _ -> []
    /// The tab's colour now, picked or given by its app.
    let private currentTabColor hwnd = groupOf hwnd |> Option.bind(fun g -> Services.program.getTabColor(hwnd,g.windows.list))
    /// A colour for the tab, and for its app or its group too while either remembers one.
    let private setTabColor hwnd color =
        onTab (fun g hwnd -> g.run(SetTabColor(hwnd,Some color))) hwnd
        AppTabColors.chosen (processPath hwnd) color
        TabTitleColors.chosen (TabTitleColors.editableTitle hwnd) color
        if (Services.program.getGroupColor hwnd).IsSome then Services.program.setGroupColor(hwnd,Some color)
    /// A colour of one's own, picked in the app's colour picker as the tab menu does: the tab
    /// takes each colour as it is picked, and Cancel or Esc gives it back the one it had.
    let private customTabColor hwnd =
        let dark = Theme.darkBar (ThemeService.currentAppearance().tabNormalBgColor)
        let initial = currentTabColor hwnd |> Option.map(Theme.colorToken dark) |> Option.defaultValue (FixedColor Drawing.Color.SteelBlue)
        let previous = Services.program.getTabColorOverride hwnd
        let show color = onTab (fun g hwnd -> g.run(SetTabColor(hwnd,color))) hwnd
        let mutable last = initial
        ColorPicker.show (Win32Helper.GetVisibleWindowRectangle hwnd) (dark,initial)
            (fun color -> last <- color; show (Some(Theme.colorChoice color)))
            (fun kept -> if kept && last<>initial then setTabColor hwnd (Theme.colorChoice last) else show previous)
    /// Something to remember or forget: a colour on the tab, or one the app keeps.
    let private canRememberTabColor hwnd =
        hasGroup hwnd && (AppTabColors.remembered (processPath hwnd) || (currentTabColor hwnd).IsSome)
    /// Remembers the tab's colour for its app, or forgets the app's.
    let private rememberTabColor hwnd =
        let path = processPath hwnd
        AppTabColors.save path (if AppTabColors.remembered path then None else currentTabColor hwnd)
    let private titleColorRemembered hwnd = TabTitleColors.remembered (TabTitleColors.editableTitle hwnd)
    /// As for the app, and not for a window without a title.
    let private canRememberTitleColor hwnd =
        hasGroup hwnd && not (String.IsNullOrWhiteSpace(TabTitleColors.editableTitle hwnd)) && (titleColorRemembered hwnd || (currentTabColor hwnd).IsSome)
    /// Remembers the tab's colour for its title, or forgets the title's.
    let private rememberTitleColor hwnd =
        TabTitleColors.save (TabTitleColors.editableTitle hwnd) (if titleColorRemembered hwnd then None else currentTabColor hwnd)
    let private titlePartChoice hwnd =
        if not (hasGroup hwnd) then None else
        TabTitleColors.partChoice hwnd (TabTitleColors.editableTitle hwnd) (currentTabColor hwnd)
    /// Something to keep for the group, or forget: a colour on the tab, or one the group keeps.
    let private canRememberGroupColor hwnd =
        hasGroup hwnd && Services.program.canKeepGroupColor hwnd && ((Services.program.getGroupColor hwnd).IsSome || (currentTabColor hwnd).IsSome)
    /// Keeps the tab's colour for its group, or forgets the group's.
    let private rememberGroupColor hwnd =
        Services.program.setGroupColor(hwnd,(if (Services.program.getGroupColor hwnd).IsSome then None else currentTabColor hwnd))
    let private canClearTabColor hwnd =
        hasGroup hwnd && TabColorActions.canClear [hwnd] (AppTabColors.remembered (processPath hwnd))
                             (titleColorRemembered hwnd) (Services.program.getGroupColor hwnd).IsSome
    /// No colour on the tab, nor for its app, its title or its group.
    let private clearTabColor hwnd =
        AppTabColors.save (processPath hwnd) None
        TabTitleColors.save (TabTitleColors.editableTitle hwnd) None
        Services.program.setGroupColor(hwnd,None)
        onTab (fun g hwnd -> g.run(SetTabColor(hwnd,None))) hwnd
    /// Whether an app's own switch is on, for the app of the window in front. `read` reaches the
    /// services only when asked: the commands are listed before any service is there.
    let private appState (read:string -> bool) hwnd = if hasApp hwnd then Some(read (processPath hwnd)) else None
    let private combinesIcons (group:IGroup) =
        match group with
        | :? GroupInfo as info -> info.combiningTurnedTo |> Option.defaultValue info.isSuperBarEnabled
        | _ -> false
    let private canChangeGroupIcon hwnd =
        groupOf hwnd |> Option.exists(fun group -> group.windows.count>1 && combinesIcons group)
    let private tabName hwnd =
        Services.program.getWindowNameOverride hwnd |> Option.defaultValue (try OS().windowFromHwnd(hwnd).text with _ -> "")
    /// Groups as rows to pick from, the most recently used first: an icon for each of its apps,
    /// the one in front first, then the title of the window in front and the other tabs' titles in
    /// strip order, so groups whose front windows share a title can be told apart and found by any
    /// of their tabs; a named group's name first.
    let private groupRows (groups:IGroup list) =
        let zorders = OS().windowZorders
        let depth hwnd = zorders.tryFind(hwnd).def(Int32.MaxValue)
        let names =
            try Services.settings.getValue "appGroupingTargets" :?> AppGroupingTarget list |> List.map(fun target -> target.id,target.name) |> Map.ofList
            with _ -> Map.empty
        groups
        |> List.map(fun group ->
            let windows = group.windows.list
            let front = windows |> List.minBy depth
            group,front)
        |> List.sortBy(fun (_,front) -> depth front)
        |> List.map(fun (group,front) ->
            let windows = group.windows.list
            let name = match group with :? GroupInfo as info -> info.ruleGroupId |> Option.bind(fun id -> Map.tryFind id names) | _ -> None
            let ordered = front :: List.filter ((<>) front) windows
            let titles = ordered |> List.map tabName |> List.filter(fun text -> not (String.IsNullOrWhiteSpace text))
            let label = Option.toList name @ titles |> String.concat " · "
            group,{ choice label (tr (Strings.TabSearch.windows windows.Length)) ignore with windows=ordered })
    /// A menu keeps its selection and destination even if the active tab changes while it is up.
    let moveTabChoices windows =
        match List.tryHead windows |> Option.bind groupOf with
        | Some source ->
            Services.desktop.groups.list
            |> List.filter(fun target -> not (obj.ReferenceEquals(target,source)) && target.windows.count>0 && live target)
            |> groupRows
            |> List.map(fun (target,choice) ->
                { choice with
                    run=fun () ->
                        match target,source with
                        | (:? GroupInfo as target),(:? GroupInfo as source) when live target && live source ->
                            let remaining = (source :> IGroup).windows.list |> set
                            for hwnd in windows do
                                if remaining.Contains hwnd then
                                    target.group.isManual <- true
                                    target.addAfterDetaching(source,hwnd)
                        | _ -> ()
                        Done })
        | None -> []

    let private stackByAppCommand =
        let mode() = Services.settings.getValue "tabStacking" :?> string
        let toggle (g:IGroup) =
            g.run ToggleStackByApp
            match g with
            | :? GroupInfo as info ->
                info.shownChoices <- info.shownChoices |> Option.map(fun s ->
                    {s with stackByApp=StackState.nextByApp (mode()) s.stackByApp s.hasDissolvedTabs
                            hasDissolvedTabs=false})
            | _ -> ()
            readAgain g
        { plain "group-stack-by-app" Strings.Commands.stackByApp GroupCommands hasGroup (onGroup toggle) with
            state=fun hwnd ->
                if not (hasGroup hwnd) then None else
                shownChoices hwnd |> Option.map(fun s ->
                    not s.hasDissolvedTabs && Option.defaultWith (fun () -> mode()<>"Off") s.stackByApp)
                |> Option.defaultWith(fun () -> mode()<>"Off") |> Some }

    let private stackStyle hwnd =
        groupOf hwnd |> Option.bind(function :? GroupInfo as info -> info.stackStyle hwnd | _ -> None)
    let private stackDisplayCommand =
        let styles = SettingsCatalog.stackStyles
        let current hwnd =
            styles |> List.tryPick(fun (text,style) -> if stackStyle hwnd=Some style then Some(tr text) else None)
            |> Option.defaultValue ""
        let options hwnd =
            match stackStyle hwnd with
            | None -> []
            | Some selected ->
                styles |> List.map(fun (text,style) ->
                    choice (tr text) (if style=selected then "✓" else "") (fun () ->
                        onGroup (fun g -> g.run(SetStackStyle(hwnd,style))) hwnd))
        { choosing "stack-display" Strings.Commands.stackDisplay TabCommands (stackStyle >> Option.isSome) options with
            current=current; choiceLabels=List.map fst styles }

    /// The saved workspaces as last written, each with how many windows it holds.
    let private workspaces() =
        let model = WorkspaceModel()
        model.loadSettings()
        model,model.workspaces.list |> List.map(fun (ws:Workspace) ->
            ws,ws.groups.list |> List.sumBy(fun group -> group.cast<WorkspaceGroup>().windows.count))
    /// Something to restore or delete.
    let private anyWorkspace (_:IntPtr) = not (snd (workspaces())).IsEmpty
    /// The saved workspaces to delete: each one deleted is said on screen, and the rest stay
    /// listed, to delete more.
    let rec private deleteChoices () : CommandChoice list =
        let model,saved = workspaces()
        saved |> List.map(fun (ws,count) ->
            { choice ws.name (tr (Strings.TabSearch.windows count)) ignore with
                concealed=false
                run=fun () ->
                    if model.isReadOnly then
                        Notice.error (tr Strings.Pages.workspaces) (tr Strings.Workspaces.unsupportedVersion)
                        Done
                    else
                        model.selected <- (ws :> Dynamic)
                        model.remove()
                        Notice.show ws.name (tr Strings.Notices.deleted)
                        Again(deleteChoices()) })
    let private pageId page =
        match page with
        | GeneralSettings -> "general"
        | AppearanceSettings -> "appearance"
        | HotKeySettings -> "shortcuts"
        | MouseGestureSettings -> "mouse-gestures"
        | ProgramSettings -> "app-rules"
        | LayoutSettings -> "workspaces"
        | DiagnosticsSettings -> "support"
    /// A setting that is on or off, turned the other way; the setting's own text names it. On
    /// the palette's settings page as a switch, not among the commands.
    let private toggle (item:SettingDefinition) key =
        { plain ("toggle-"+item.id) item.text SettingsCommands always (fun hwnd ->
              let current = Services.settings.getValue key :?> bool
              Services.settings.setValue(key,box (not current))
              // Read after the setting notification has queued the group's change.
              if key="keepInactiveOffScreen" then onGroup readAgain hwnd)
          with listed=false }
    let private iconChoices id restoreKey hwnd title restore current apply applyEmoji tabs =
        let pick (path:string,label) =
            let item = choice label (if current=Some path then tr Strings.TabMenu.currentIcon else "") (fun () -> apply (Some path))
            if path.StartsWith("builtin:",StringComparison.Ordinal) && not(TabIconChoices.isEmoji path) then
                keyed (ChoiceShortcut.key id path) item
            else item
        let section label entries = { choice (tr label) "" ignore with concealed=false; run=fun () -> Choose(List.map pick entries) }
        [ section Strings.TabMenu.systemTabIcons (TabIconChoices.windows |> List.map(fun (path,label) -> path,tr label))
          let applications = TabIconChoices.applications()
          if not applications.IsEmpty then section Strings.TabMenu.appTabIcons applications
          let recent = GroupIconFile.recentItems Services.settings.root
          if not recent.IsEmpty then section Strings.TabMenu.recentTabIcons recent
          choice (tr Strings.TabMenu.websiteIcons) "" (fun () ->
              TabIconPicker.chooseWebsite apply)
          choice (tr Strings.TabMenu.chooseEmoji) "" (fun () ->
              TabIconPicker.chooseEmoji {new System.Windows.Forms.IWin32Window with member _.Handle=hwnd} applyEmoji tabs)
          choice (tr Strings.TabMenu.chooseTabIconFile) "" (fun () ->
              TabIconPicker.chooseFor title {new System.Windows.Forms.IWin32Window with member _.Handle=hwnd}
                  apply)
          if id="tab-icon" then
              let current = Services.program.getTabIconLayout hwnd
              for layout,label in SettingsCatalog.tabIconLayouts do
                  choice (tr label) (if current=layout then "✓" else "") (fun () ->
                      onTab (fun g hwnd -> g.run(SetTabIconLayouts([hwnd],layout))) hwnd)
          keyed restoreKey (choice (tr restore) "" (fun () -> apply None)) ]

    let private tagAction scope id text enabled action =
        { plain id text GroupCommands enabled (fun hwnd ->
              Services.tryGet<IWindowTags>() |> Option.iter(fun service -> service.Run(action hwnd))) with scope=scope }
    let private taggable hwnd =
        hwnd<>IntPtr.Zero && (hasGroup hwnd || (WinUserApi.IsWindow hwnd &&
            Services.tryGet<IFilterService>() |> Option.exists(fun filter -> WindowTags.selectable filter hwnd)))
    let private focusing _ = Services.tryGet<IWindowTags>() |> Option.exists(fun service -> service.Focusing)
    let private focusAction id enabled action =
        { fromCatalog id GroupCommands enabled (fun hwnd ->
              Services.tryGet<IWindowTags>() |> Option.iter(fun service -> service.Run(action hwnd)))
          with scope=WhileEnabled }
    let private focusAliases = ["focus-window";"focus-group";"add-window-to-focus";"add-group-to-focus";"end-focus"]
    let private hasTags _ = Services.tryGet<IWindowTags>() |> Option.exists(fun service -> not service.Snapshot.tags.IsEmpty)
    let private hasScope _ =
        Services.tryGet<IWindowTags>() |> Option.exists(fun service ->
            not service.AltTabScope.IsEmpty || not service.Snapshot.tags.IsEmpty || not (service.ScopeGroups()).IsEmpty)
    let rec altTabChoices replace (service:IWindowTags) =
        let state,_,_,groups = WindowTags.scopeChoices service
        let current = service.AltTabScope
        let row source label color windows =
            let selected = match source with None -> current.IsEmpty | Some source -> List.contains source current
            let run() =
                // Explicit command lines are idempotent. The palette stays up for more picks.
                if replace then
                    service.Run(SetAltTabScope (Option.toList source))
                    Done
                else
                    service.Run(ToggleAltTabSource source)
                    Again (altTabChoices false service)
            {choice label (if selected then "✓" else "") ignore with swatch=color;windows=windows;run=run;concealed=false}
        [ yield row None (tr Strings.AppRules.allWindows) None []
          for tag in state.tags do
              yield row (Some(ScopeTag tag.tagId)) (WindowTags.label tag) (Some tag.tintColor) []
          for group,_ in groups do
              yield row (Some(ScopeGroup group.token)) (tr Strings.Workspaces.group+" · "+group.groupLabel) None group.groupWindows ]

    let private chooseTag id text available action =
        { choosing id text GroupCommands available (fun _ ->
              match Services.tryGet<IWindowTags>() with
              | None -> []
              | Some service ->
                  service.Snapshot.tags |> List.map(fun tag ->
                      {choice (WindowTags.label tag) "" (fun () -> service.Run(action tag.tagId)) with
                          swatch=Some tag.tintColor; shortcutKey=Some(WindowTags.key tag.tagId)}))
          with scope=WhileEnabled }

    let all : Command list = [
        fromCatalog "next-tab" TabCommands hasOtherVisibleTabs (onGroup(fun g -> g.switchWindow(true,false)))
        fromCatalog "previous-tab" TabCommands hasOtherVisibleTabs (onGroup(fun g -> g.switchWindow(false,false)))
        for number in 1..9 do
            let available hwnd = groupOf hwnd |> Option.exists(fun group -> group.windows.count>=number)
            plain $"switch-to-tab-{number}" (Strings.Commands.switchToTab number) TabCommands available
                (onGroup(fun group -> group.run(ActivateTabAt(number-1))))
        fromCatalog "last-used-tab" TabCommands hasOtherTabs (onGroup(fun g -> g.switchToLastActive false))
        plain "switch-group-windows" Strings.Commands.switchGroupWindows TabCommands hasOtherTabs
            (fun hwnd -> Services.program.switchGroupWindows hwnd)
        // Opened over any window, so their keys are held everywhere.
        { fromCatalog "search-tabs" TabCommands always (fun _ -> Services.program.toggleSearch None) with scope=Everywhere }
        { fromCatalog "switch-groups" TabCommands always (fun _ -> Services.program.toggleSearch (Some GroupScope)) with scope=Everywhere }
        { fromCatalog "command-palette" TabCommands always (fun _ -> Services.program.toggleSearch (Some ActionScope)) with scope=Everywhere }
        { plain "open-window-switcher" Strings.Commands.openSwitcher TabCommands always (fun _ ->
              Services.tryGet<IWindowSwitcher>() |> Option.iter(fun switcher -> switcher.OpenForMouse())) with scope=Everywhere }
        fromCatalog "new-tab" TabCommands hasGroup (fun hwnd -> Services.program.newTab hwnd)
        // As the tab menu's Close: the window of the tab in front, and only a tab's.
        fromCatalog "close-tab" TabCommands hasGroup (fun hwnd -> if hasGroup hwnd then OS().windowFromHwnd(hwnd).close())
        // Arms the group in front, so only with one that has tabs to pick from.
        { fromCatalog "number-leader" TabCommands hasOtherTabs (fun _ ->
              if Services.settings.getValue "enableNumberLeader" :?> bool then NumberLeaderRequest.toggle.Trigger())
          with listed=false }
        // The tab menu's commands for the tab in front.
        plain "rename-tab" Strings.Commands.renameTab TabCommands hasGroup (onTab(fun g hwnd -> g.run(RenameTab hwnd)))
        plain "reset-tab-name" Strings.Commands.resetTabName TabCommands hasGroup (onTab(fun g hwnd -> g.run(ResetTabName hwnd)))
        stackDisplayCommand
        plain "pin-tab" Strings.Commands.pinTab TabCommands hasGroup (onTab(fun g hwnd -> g.run(SetTabPinned(hwnd,not (PinnedTabs.contains hwnd)))))
        // As the tab menu's Color: the palette, a colour of one's own, remembering the colour for
        // the app, and none. The last three are actions of their own too, to be found by name.
        choosing "tab-color" Strings.Commands.tabColor TabCommands hasGroup (fun hwnd ->
            let current = currentTabColor hwnd
            let path = processPath hwnd
            let remembered = AppTabColors.remembered path
            let rules = Services.settings.getValue "tabTitleColors" :?> TabTitleColor list
            let title = TabTitleColors.editableTitle hwnd
            let remembersTitle = TitleColors.remembers rules title
            let targetGroup = if (Services.program.getGroupColor hwnd).IsSome then groupOf hwnd else None
            // Preview only tabs whose winning colour source will change when this choice is saved.
            let follows sameGroup other =
                if other=hwnd || (Services.program.getTabColorOverride other).IsSome then false
                else
                    let otherPath = processPath other
                    let sameApp = AppIdentity.same path otherPath
                    if not sameGroup && not remembersTitle && not (remembered && sameApp) then false
                    else
                        let matchedTitle =
                            TitleColors.forApp rules otherPath |> Option.bind(fun lookup ->
                                TabTitleColors.tryMatch other (fun name -> lookup name |> Option.map(fun _ -> name)))
                        match matchedTitle with
                        | Some name -> remembersTitle && String.Equals(title,name,StringComparison.OrdinalIgnoreCase)
                        | None -> sameGroup || (remembered && sameApp && (Services.program.getGroupColor other).IsNone)
            let followers =
                if not remembered && not remembersTitle && targetGroup.IsNone then []
                else
                    Services.desktop.groups.list |> List.filter live |> List.collect(fun group ->
                        let sameGroup = targetGroup |> Option.exists(fun target -> target.hwnd=group.hwnd)
                        group.windows.list |> List.filter (follows sameGroup) |> List.map(fun other -> group,other))
            let colorFollowers color = for group,other in followers do group.run(SetTabColor(other,color))
            // Preview with temporary overrides so Escape can restore each tab's normal source.
            let tryOn color = fun () ->
                onTab (fun g hwnd -> g.run(SetTabColor(hwnd,color))) hwnd
                colorFollowers color
            let original = Services.program.getTabColorOverride hwnd
            let undo = Some(fun () ->
                onTab (fun g hwnd -> g.run(SetTabColor(hwnd,original))) hwnd
                colorFollowers None)
            // On commit the remembered colours take over from the preview.
            let choose color = fun () ->
                setTabColor hwnd color
                colorFollowers None
            [ for index in Theme.tabColorOrder do
                yield { choice (tr Strings.Settings.tabColorNames.[index]) (if current=Some(PaletteColor index) then "✓" else "") (choose (PaletteColor index))
                        with shortcutKey=Some(groupKey "tab-color" index); swatch=Some(tabColour index); preview=Some(tryOn (Some(PaletteColor index))); undo=undo }
              yield choice (tr Strings.Settings.customTabColor) "" (fun () -> customTabColor hwnd)
              // Off with nothing to remember, as the tab menu greys it.
              if canRememberTitleColor hwnd then
                  yield keyed "remember-title-color" (choice (tr Strings.Settings.rememberTitleColor) (if titleColorRemembered hwnd then "✓" else "") (fun () -> rememberTitleColor hwnd))
              match TabTitleColors.partChoice hwnd title current with
              | Some(part,run) ->
                  yield keyed "remember-title-part-color" (choice (tr (Strings.Settings.titlePartColorLabel part)) (if part.IsSome then "✓" else "") run)
              | None -> ()
              if canRememberTabColor hwnd then
                  yield keyed "remember-tab-color" (choice (tr Strings.Settings.rememberTabColor) (if remembered then "✓" else "") (fun () -> rememberTabColor hwnd))
              if canRememberGroupColor hwnd then
                  yield keyed "remember-group-color" (choice (tr Strings.Settings.rememberGroupColor) (if (Services.program.getGroupColor hwnd).IsSome then "✓" else "") (fun () -> rememberGroupColor hwnd))
              if TabColorActions.canClear [hwnd] remembered remembersTitle targetGroup.IsSome then
                  yield keyed "clear-tab-color" (choice (tr Strings.Settings.clearTabColor) "" (fun () -> clearTabColor hwnd))
              yield keyed "manage-title-colors" (choice (tr Strings.Settings.manageTitleColors) "" (fun () -> TabTitleColors.manage hwnd)) ])
        { choosing "tab-icon" Strings.Commands.tabIcon TabCommands hasGroup (fun hwnd ->
            let target = groupOf hwnd
            let tabs =
                match target with
                | Some (:? GroupInfo as info) -> Some info.group.zorder
                | _ -> None
            iconChoices "tab-icon" "restore-tab-icon" hwnd Strings.TabMenu.tabIcon Strings.TabMenu.restoreTabIcon (Services.program.getTabIcon hwnd)
                (fun path -> onTab (fun g hwnd -> g.run(SetTabIcon(hwnd,path))) hwnd)
                (fun path -> target |> Option.iter(fun group -> group.run(SetActiveTabIcon path))) tabs) with
            choiceLabels=List.map snd SettingsCatalog.tabIconLayouts }
        plain "change-tab-icon" Strings.Commands.changeTabIcon TabCommands hasGroup (onTab(fun group hwnd ->
            TabIconPicker.choose {new System.Windows.Forms.IWin32Window with member _.Handle=hwnd}
                (fun path -> group.run(SetTabIcon(hwnd,path)))))
        plain "restore-tab-icon" Strings.Commands.restoreTabIcon TabCommands (fun hwnd -> hasGroup hwnd && (Services.program.getTabIcon hwnd).IsSome)
            (onTab (fun g hwnd -> g.run(SetTabIcon(hwnd,None))))
        plain "custom-tab-color" Strings.Commands.customTabColor TabCommands hasGroup customTabColor
        plain "remember-title-color" Strings.Commands.rememberTitleColor TabCommands canRememberTitleColor rememberTitleColor
        plain "remember-title-part-color" Strings.Commands.rememberTitlePartColor TabCommands (titlePartChoice >> Option.isSome)
            (fun hwnd -> titlePartChoice hwnd |> Option.iter(fun (_,run) -> run()))
        plain "remember-tab-color" Strings.Commands.rememberTabColor TabCommands canRememberTabColor rememberTabColor
        plain "remember-group-color" Strings.Commands.rememberGroupColor TabCommands canRememberGroupColor rememberGroupColor
        plain "clear-tab-color" Strings.Commands.clearTabColor TabCommands canClearTabColor clearTabColor
        { plain "manage-title-colors" Strings.Commands.manageTitleColors TabCommands always (fun hwnd -> TabTitleColors.manage hwnd) with scope=Everywhere }
        plain "move-tab-left" Strings.Commands.moveTabLeft TabCommands hasOtherVisibleTabs (onTab(fun g hwnd -> g.run(MoveTab(hwnd,-1))))
        plain "move-tab-right" Strings.Commands.moveTabRight TabCommands hasOtherVisibleTabs (onTab(fun g hwnd -> g.run(MoveTab(hwnd,1))))
        { plain "new-group" { caption=Strings.GroupEditor.newGroup; description=Strings.Commands.newGroupDescription; keywords=Strings.Commands.addExisting.keywords } GroupCommands always (fun owner ->
              let entries = Services.program.windowCandidates None
              let prompt = tr Strings.GroupEditor.newGroup
              match Services.tryGet<ISplitPanePicker>() with
              | Some picker when not entries.IsEmpty ->
                  let mutable target : IGroup option = None
                  picker.showForMerge(owner,prompt,tr Strings.TabMenu.createGroupCount,entries,fun hwnd ->
                      if WinUserApi.IsWindow hwnd then
                          let group =
                              match target with
                              | Some group -> group
                              | None ->
                                  let group = Services.desktop.createGroup(Services.settings.getValue("combineIconsInTaskbar") :?> bool)
                                  (group :?> GroupInfo).group.isManual <- true
                                  target <- Some group
                                  group
                          Services.desktop.addExistingWindow(group.hwnd,hwnd))
              | Some _ -> Notice.show prompt (tr Strings.TabMenu.splitNoWindows)
              | None -> ()) with scope=Everywhere }
        { plain "close-windows" { caption=Strings.TabMenu.closeWindows; description=Strings.TabMenu.closeWindows; keywords=Strings.Commands.closeAllTabs.keywords } TabCommands always (fun owner ->
              Services.tryGet<IWindowClosePicker>() |> Option.iter(fun picker -> picker.show(owner,Services.program.windowCandidates None))) with scope=Everywhere }
        plain "add-existing-window" Strings.Commands.addExisting GroupCommands hasGroup (onGroup(fun g -> g.run AddExistingWindow))
        plain "sort-tabs" Strings.Commands.sortTabs TabCommands hasOtherTabs (onGroup(fun g -> g.run SortTabs))
        plain "close-other-tabs" Strings.Commands.closeOtherTabs TabCommands hasOtherVisibleTabs (onTab(fun g hwnd -> g.run(CloseOtherTabs hwnd)))
        plain "close-tabs-after" Strings.Commands.closeTabsAfter TabCommands hasOtherVisibleTabs (onTab(fun g hwnd -> g.run(CloseTabsAfter hwnd)))
        plain "close-app-tabs" Strings.Commands.closeAppTabs TabCommands hasGroup (onTab(fun g hwnd -> g.run(CloseAppTabs hwnd)))
        plain "close-all-tabs" Strings.Commands.closeAllTabs TabCommands hasGroup (onGroup(fun g -> g.run CloseAllTabs))
        plain "detach-tab" Strings.Commands.detachTab TabCommands hasOtherTabs
              (fun hwnd -> Services.program.detachTab hwnd)
        // Palette only, not in the tab menu: every tab but the one in front is taken out on its own.
        plain "ungroup-tabs" Strings.Commands.ungroupTabs GroupCommands hasOtherTabs
              (fun hwnd ->
                  groupOf hwnd |> Option.iter(fun g ->
                      for other in g.windows.list do
                          if other<>hwnd then Services.program.detachTab other))
        // Its opposite, palette only too: every window of the app in front joins this group, from
        // other groups or on its own, as moving each tab to it does.
        plain "group-app" Strings.Commands.groupApp GroupCommands (fun hwnd -> not (appWindowsElsewhere hwnd).IsEmpty)
              (fun hwnd ->
                  match groupOf hwnd with
                  | Some(:? GroupInfo as target) when live target ->
                      for source,other in appWindowsElsewhere hwnd do
                          match source with
                          | :? GroupInfo as source when live source ->
                              target.group.isManual <- true
                              target.addAfterDetaching(source,other)
                          | _ -> ()
                  | _ -> ())
        // The group editor: the group in front as a picture to rearrange, applied when saved.
        // Over the desktop in view, with its groups and loose windows alike, and the same key puts
        // it away: asked only with a tab in front, it could not be opened from a window without
        // tabs, nor closed by its key while it was in front itself.
        { fromCatalog "edit-groups" GroupCommands always (fun hwnd -> Services.program.editGroups hwnd) with scope=Everywhere }
        tagAction WhileEnabled "edit-window-tags" Strings.Tags.assign taggable (fun hwnd -> EditTags [hwnd])
        // Keep existing hotkeys, gestures and command lines working without a second palette entry.
        { tagAction WhileEnabled "edit-tags" Strings.Tags.manage always ManageTags with listed=false }
        tagAction Everywhere "manage-tags" Strings.Tags.manage always ManageTags
        tagAction Everywhere "search-tags" Strings.Tags.search always (fun _ -> BrowseTags None)
        { choosing "alt-tab-scope" Strings.Tags.altTab GroupCommands hasScope (fun _ ->
              Services.tryGet<IWindowTags>() |> Option.map (altTabChoices false) |> Option.defaultValue [])
          with scope=WhileEnabled; choiceLabels=[Strings.AppRules.allWindows]
               current=fun _ -> Services.tryGet<IWindowTags>() |> Option.bind WindowTags.altTabName |> Option.defaultValue (tr Strings.AppRules.allWindows) }
        { tagAction WhileEnabled "follow-alt-tab-scope" Strings.Tags.followScope
              (fun _ -> Services.tryGet<IWindowTags>() |> Option.exists(fun service -> not service.AltTabScope.IsEmpty))
              (fun _ -> ToggleFollowScope)
          with state=fun _ -> Services.tryGet<IWindowTags>() |> Option.map(fun service -> service.FollowingScope) }
        { focusAction "focus-mode" (fun hwnd -> focusing hwnd || taggable hwnd)
              (fun hwnd -> if focusing hwnd then EndFocus else StartFocus(FocusGroup hwnd))
          with choiceLabels=[Strings.Tags.focusWindow.caption;Strings.Tags.focusGroup.caption] }
        focusAction "peek-focus" (fun hwnd -> focusing hwnd && Services.settings.getValue "focusBackground"=box "Mask")
            (fun _ -> PeekFocus None)
        { focusAction "add-to-focus" (fun hwnd -> focusing hwnd && taggable hwnd) (FocusGroup >> ExtendFocus)
          with choiceLabels=[Strings.Tags.extendWindow.caption;Strings.Tags.extendGroup.caption] }
        chooseTag "focus-tag" Strings.Tags.focusTag hasTags (FocusTag >> StartFocus)
        tagAction WhileEnabled "focus-timer" Strings.FocusTimer.command focusing (fun _ -> ShowFocusTimer)
        for id,caption,operation in ["cycle-tag",Strings.Tags.cycle,NextTagged
                                     "show-tag-windows",Strings.Tags.show,ShowTagged
                                     "minimize-tag-windows",Strings.Tags.minimize,MinimizeTagged
                                     "merge-tag-windows",Strings.Tags.merge,MergeTagged] do
            chooseTag id {Strings.Tags.manage with caption=caption} hasTags (fun tag -> ApplyTagOperation(tag,operation))
        chooseTag "add-tag-to-focus" Strings.Tags.extendTag (fun hwnd -> focusing hwnd && hasTags hwnd) (FocusTag >> ExtendFocus)
        // Previously saved shortcuts and scripts keep their original start-only or exit-only action.
        { tagAction WhileEnabled "focus-window" Strings.Tags.focusWindow taggable (FocusGroup >> StartFocus) with listed=false }
        { tagAction TabbedWindow "focus-group" Strings.Tags.focusGroup hasGroup (FocusGroup >> StartFocus) with listed=false }
        { tagAction WhileEnabled "add-window-to-focus" Strings.Tags.extendWindow (fun hwnd -> focusing hwnd && taggable hwnd) (FocusGroup >> ExtendFocus) with listed=false }
        { tagAction TabbedWindow "add-group-to-focus" Strings.Tags.extendGroup (fun hwnd -> focusing hwnd && hasGroup hwnd) (FocusGroup >> ExtendFocus) with listed=false }
        { tagAction WhileEnabled "end-focus" Strings.Tags.stop focusing (fun _ -> EndFocus) with listed=false }
        choosing "move-tab-to-group" Strings.Commands.moveTabToGroup TabCommands hasGroup (fun hwnd -> moveTabChoices [hwnd])
        // The tab menu's commands for the group, and for the app of the window in front.
        // A switch, as the setting it overrides is, showing the group's own choice. Until the group
        // has been read: the layout kept on the window, or else the setting the group follows.
        // Turned here, the palette shows the row again at once, before the group's thread has
        // turned it: the value kept for it is turned too, and read again to be sure.
        { plain "group-icons-only" Strings.Commands.iconsOnly GroupCommands hasGroup (onGroup(fun g ->
              g.run ToggleIconsOnly
              match g with
              | :? GroupInfo as info -> info.shownChoices <- info.shownChoices |> Option.map(fun shown -> {shown with iconOnly=not shown.iconOnly})
              | _ -> ()
              readAgain g))
            with state=fun hwnd ->
                    if not (hasGroup hwnd) then None
                    else
                        match shownChoices hwnd,WindowTabLayout.read hwnd with
                        | Some shown,_ -> Some shown.iconOnly
                        | None,Some layout when not layout.inheritIcons -> Some layout.iconOnly
                        | None,_ -> Some(Services.settings.getValue("showIconsOnly") :?> bool) }
        stackByAppCommand
        { choosing "group-defaults" Strings.Commands.groupDefaults GroupCommands hasGroup resetGroupChoices with
            choiceLabels=List.map (fun (_,label,_,_) -> label) groupDefaults }
        { plain "group-column-width" Strings.Commands.groupColumnWidth GroupCommands hasGroup ignore with
            run=fun hwnd ->
                let low,high = SettingsCatalog.columnWidthRange
                let width = shownChoices hwnd |> Option.map(fun s -> s.columnWidth) |> Option.defaultWith(fun () -> Services.settings.getValue "tabColumnWidth" :?> int)
                Ask { kind=NumberQuestion(low,high); live=false; prompt=tr Strings.Commands.groupColumnWidth.caption
                      value=string width; hint=tr (Strings.TabSearch.numberPrompt low high)
                      accept=fun typed ->
                          match Int32.TryParse typed with
                          | true,value when value>=low && value<=high ->
                              onGroup (fun g -> g.run(SetGroupColumnWidth value); readAgain g) hwnd
                              None
                          | _ -> Some(tr (Strings.TabSearch.numberRefused low high)) } }
        { plain "group-border-visible" Strings.Commands.groupBorderVisible GroupCommands hasGroup (onGroup(fun g ->
              g.run ToggleGroupBorder
              readAgain g))
            with state=fun hwnd ->
                shownChoices hwnd |> Option.map(fun shown -> shown.border.enabledFor (Services.settings.getValue "showGroupBorders" :?> bool)) }
        { plain "group-border-active-only" Strings.Commands.borderActiveOnly GroupCommands hasGroup (onGroup(fun g ->
              g.run ToggleBorderActiveOnly
              readAgain g))
            with state=fun hwnd -> shownChoices hwnd |> Option.map(fun shown -> shown.border.activeOnly) }
        { plain "group-border-tabs" Strings.Commands.borderTabs GroupCommands hasGroup (onGroup(fun g ->
              g.run ToggleBorderTabs
              readAgain g))
            with state=fun hwnd -> shownChoices hwnd |> Option.map(fun shown -> shown.border.includeTabs) }
        // Preserve existing shortcuts and gestures without a second palette entry.
        { plain "group-border-inherit" Strings.Commands.useGlobalBorder GroupCommands hasGroup
              (onGroup(fun g -> g.run UseGlobalBorder; readAgain g)) with listed=false }
        { choosing "group-border-width" Strings.Commands.borderWidth GroupCommands hasGroup (snd borderWidthChoice)
            with current=fst borderWidthChoice; choiceLabels=List.map fst GroupBorder.widths }
        { choosing "group-border-radius" Strings.Commands.borderRadius GroupCommands hasGroup (snd borderRadiusChoice)
            with current=fst borderRadiusChoice; choiceLabels=List.map fst GroupBorder.radii }
        { choosing "group-border-opacity" Strings.Commands.borderOpacity GroupCommands hasGroup (snd borderOpacityChoice)
            with current=fst borderOpacityChoice; choiceLabels=List.map fst GroupBorder.opacities }
        { choosing "group-border-color" Strings.Commands.borderColor GroupCommands hasGroup borderColors
            with current=borderColorNow; choiceLabels=Strings.TabMenu.borderHex :: List.map fst GroupBorder.colors }
        { choosing "group-tab-position" Strings.Commands.groupTabPosition GroupCommands hasGroup (snd positionChoice) with current=fst positionChoice; choiceLabels=Strings.TabMenu.useGlobalBorder :: List.map fst positions }
        { plain "group-always-on-top" Strings.Commands.groupTopmost GroupCommands WinUserApi.IsWindow (fun hwnd ->
              match groupOf hwnd with
              | Some g -> g.run ToggleGroupTopmost; readAgain g
              | None when WinUserApi.IsWindow hwnd ->
                  let window = OS().windowFromHwnd hwnd
                  if window.isTopMost then
                      window.makeNotTopMost()
                      if not window.isTopMost then StandalonePinnedFrames.hide hwnd
                  else
                      window.makeTopMost()
                      if window.isTopMost then StandalonePinnedFrames.show hwnd
              | None -> ())
          with scope=Everywhere
               state=fun hwnd ->
                   if hasGroup hwnd then Some(shownChoices hwnd |> Option.exists(fun shown -> shown.alwaysOnTop))
                   elif WinUserApi.IsWindow hwnd then Some(OS().windowFromHwnd(hwnd).isTopMost)
                   else None }
        { plain "minimize-window" Strings.Commands.minimizeWindow GroupCommands canManageWindow (fun hwnd ->
              if canManageWindow hwnd then WinUserApi.PostMessage(hwnd,WindowMessages.WM_SYSCOMMAND,IntPtr(0xF020),IntPtr.Zero) |> ignore)
          with scope=Everywhere }
        { plain "maximize-window" Strings.Commands.toggleMaximizeWindow GroupCommands canMaximizeWindow (fun hwnd ->
              if canMaximizeWindow hwnd then
                  let cmd = if OS().windowFromHwnd(hwnd).isMaximized then 0xF120 else 0xF030
                  WinUserApi.PostMessage(hwnd,WindowMessages.WM_SYSCOMMAND,IntPtr(cmd),IntPtr.Zero) |> ignore)
          with scope=Everywhere }
        { plain "snap-window-left" Strings.Commands.snapWindowLeft GroupCommands canResizeWindow (snapWindowHalf false)
          with scope=Everywhere }
        { plain "snap-window-right" Strings.Commands.snapWindowRight GroupCommands canResizeWindow (snapWindowHalf true)
          with scope=Everywhere }
        { plain "move-window-next-monitor" Strings.Commands.moveWindowNextMonitor GroupCommands hasMultipleMonitors moveWindowNextMonitor
          with scope=Everywhere }
        { plain "close-window" Strings.Commands.closeWindow GroupCommands canManageWindow (fun hwnd ->
              if canManageWindow hwnd then OS().windowFromHwnd(hwnd).close())
          with scope=Everywhere }
        windowBehavior "group-keep-window-sizes" Strings.Commands.keepWindowSizes ToggleKeepWindowSizes
            (fun shown -> shown.keepWindowSizes)
        windowBehavior "group-inactive-off-screen" Strings.Commands.inactiveOffScreen ToggleInactiveOffScreen
            (fun shown -> shown.transparentMode)
        { choosing "group-tab-alignment" Strings.Commands.groupTabAlignment GroupCommands hasGroup (snd alignmentChoice) with current=fst alignmentChoice; choiceLabels=Strings.TabMenu.useGlobalBorder :: SettingsCatalog.alignmentLabels false @ SettingsCatalog.alignmentLabels true }
        { choosing "group-auto-hide" Strings.Commands.groupAutoHide GroupCommands hasGroup (snd autoHideChoice) with current=fst autoHideChoice; choiceLabels=Strings.TabMenu.useGlobalBorder :: List.map fst autoHides }
        { plain "combine-group-taskbar-icons" Strings.Commands.combineGroupIcons GroupCommands hasGroup (onGroup(fun g ->
              match g with
              // From the group's thread, as its tab menu does: a group just rebuilt has no strip yet.
              // The palette shows the row again at once, before the rebuilt group is there.
              | :? GroupInfo as info ->
                  info.combiningTurnedTo <- Some(not info.isSuperBarEnabled)
                  info.invokeGroup(fun () -> Services.desktop.restartGroup(info.group.hwnd,Some(not info.isSuperBarEnabled)))
              | _ -> ()))
          with state=fun hwnd -> groupOf hwnd |> Option.map combinesIcons }
        choosing "change-group-icon" Strings.Commands.changeGroupIcon GroupCommands canChangeGroupIcon (fun hwnd ->
            let apply path = Services.program.setGroupIcon(hwnd,path)
            iconChoices "change-group-icon" "restore-group-icon" hwnd Strings.TabMenu.taskbarIcon Strings.TabMenu.restoreTaskbarIcon (Services.program.groupIcon hwnd)
                apply apply None)
        plain "restore-group-icon" Strings.Commands.restoreGroupIcon GroupCommands canChangeGroupIcon (fun hwnd -> Services.program.setGroupIcon(hwnd,None))
        // The app's own switches: each shows whether it is on for the app in front, with or
        // without tabs, so their keys are held everywhere.
        { plain "tabs-for-app" Strings.Commands.tabsForApp GroupCommands hasApp (fun hwnd ->
              let path = processPath hwnd
              AppTabbing.setEnabled [path] (not (Services.filter.getIsTabbingEnabledForProcess path)))
          with scope=Everywhere; state=appState (fun path -> Services.filter.getIsTabbingEnabledForProcess path) }
        { plain "auto-group-app" Strings.Commands.autoGroupApp GroupCommands (fun hwnd -> hasApp hwnd && (Services.program.autoGroupingForApp (processPath hwnd)).editable) (fun hwnd ->
              let path = processPath hwnd
              Services.program.setAutoGroupingEnabled path (not (Services.program.autoGroupingForApp path).selected))
          with scope=Everywhere; state=appState (fun path -> (Services.program.autoGroupingForApp path).selected) }
        { plain "number-shortcut-for-app" Strings.Commands.numberShortcutForApp GroupCommands hasApp (fun hwnd ->
              let path = processPath hwnd
              NumberShortcutRules.setEnabled path (not (NumberShortcutRules.enabled path)))
          with scope=Everywhere; state=appState NumberShortcutRules.enabled }
        { plain "tab-shortcuts-for-app" Strings.Commands.tabShortcutsForApp GroupCommands hasApp (fun hwnd ->
              let path = processPath hwnd
              ShortcutRules.setEnabled path (not (ShortcutRules.enabled path)))
          with scope=Everywhere; state=appState ShortcutRules.enabled }
        { plain "mouse-gestures-for-app" Strings.Commands.mouseGesturesForApp GroupCommands hasApp (fun hwnd ->
              let path = processPath hwnd
              MouseGestureRules.setEnabled path (not (MouseGestureRules.enabled path)))
          with scope=Everywhere; state=appState MouseGestureRules.enabled }
        // A window chosen from a list goes beside the tab in front, as from the tab menu.
        fromCatalog "split-next" SplitCommands hasOtherTabs (onGroup(fun g -> g.splitWithNext()))
        fromCatalog "split-pick-right" SplitCommands hasGroup (onGroup(fun g -> g.pickPane(SideBySide,Second)))
        fromCatalog "split-pick-below" SplitCommands hasGroup (onGroup(fun g -> g.pickPane(Stacked,Second)))
        fromCatalog "split-pick-left" SplitCommands hasGroup (onGroup(fun g -> g.pickPane(SideBySide,First)))
        fromCatalog "split-pick-above" SplitCommands hasGroup (onGroup(fun g -> g.pickPane(Stacked,First)))
        fromCatalog "split-focus-left" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(FocusToward PaneLeft)))
        fromCatalog "split-focus-right" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(FocusToward PaneRight)))
        fromCatalog "split-focus-up" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(FocusToward PaneUp)))
        fromCatalog "split-focus-down" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(FocusToward PaneDown)))
        fromCatalog "split-focus-other" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit FocusOther))
        fromCatalog "split-swap" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(Swap None)))
        fromCatalog "split-equalize" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(Equalize None)))
        fromCatalog "split-turn" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(ToggleAxis None)))
        fromCatalog "split-close-pane" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(ClosePane None)))
        fromCatalog "split-end" SplitCommands hasSplit (onGroup(fun g -> g.executeSplit(EndSplit None)))
        let hasTemplates _ = not (GroupTemplates.tryList().IsEmpty)
        plain "save-group-template" (Strings.GroupTemplates.text Strings.GroupTemplates.save) GroupCommands hasGroup (fun hwnd -> Services.program.saveGroupTemplate hwnd)
        choosing "new-group-from-template" (Strings.GroupTemplates.text Strings.GroupTemplates.openGroup) AppCommands hasTemplates (fun _ ->
            GroupTemplates.list() |> List.map(fun template ->
                templateChoice template (fun () -> Services.program.openGroupTemplate template.id)))
        choosing "manage-group-templates" (Strings.GroupTemplates.text Strings.GroupTemplates.manage) AppCommands hasTemplates (fun _ ->
            GroupTemplates.list() |> List.map(fun template ->
                { templateChoice template ignore with
                    concealed=false
                    run=fun () -> Choose [
                        choice (tr Strings.GroupTemplates.edit) "" (fun () -> Services.program.editGroupTemplate template.id)
                        choice (tr Strings.GroupTemplates.openGroup) "" (fun () -> Services.program.openGroupTemplate template.id)
                        choice (tr Strings.GroupTemplates.delete) "" (fun () -> GroupTemplates.delete template.id) ] }))
        fromCatalog "save-workspace" WorkspaceCommands always (fun _ -> Services.program.saveWorkspace())
        fromCatalog "restore-workspace" WorkspaceCommands always (fun _ -> Services.program.restoreWorkspace())
        choosing "restore-workspace-named" Strings.Commands.restoreWorkspaceNamed WorkspaceCommands anyWorkspace (fun _ ->
            snd (workspaces()) |> List.map(fun (ws,count) ->
                choice ws.name (tr (Strings.TabSearch.windows count)) (fun () -> Services.program.restoreWorkspaceNamed ws.name)))
        choosing "delete-workspace" Strings.Commands.deleteWorkspace WorkspaceCommands anyWorkspace (fun _ -> deleteChoices())
        for id,label,action in TabThemeActions.entries do
            let text = {Strings.Settings.tabColorPreset with caption=label;description=Strings.Themes.title}
            plain id text SettingsCommands always (fun _ ->
                Services.tryGet<ITabThemeActions>() |> Option.iter(fun themes -> themes.Run action))
        // The buttons beside the Appearance page's preset list, for the look in use.
        plain "swap-tab-colors" Strings.Commands.swapTabColors SettingsCommands always (fun _ ->
            Services.settings.updateAppearance(PaletteEditing.swapColors (ThemeService.currentIsDark())))
        // Never dimmed, as no settings command is: with nothing to reset it changes nothing.
        plain "reset-tab-colors" Strings.Commands.resetTabColors SettingsCommands always (fun _ ->
            Services.settings.updateAppearance(PaletteEditing.resetColors (ThemeService.currentIsDark())))
        plain "open-settings" Strings.Commands.openSettings SettingsCommands always (fun _ -> Services.managerView.show())
        // The pages are reached from the palette's settings page; these are for keys and the command line.
        for page in [GeneralSettings;AppearanceSettings;HotKeySettings;MouseGestureSettings;ProgramSettings;LayoutSettings;DiagnosticsSettings] do
            { plain ("open-settings-"+pageId page) (Strings.Commands.settingsPage (Strings.Pages.title page)) SettingsCommands always
                    (fun _ -> Services.managerView.show page)
              with listed=false }
        for item in SettingsCatalog.all do
            match item.binding with
            | Toggle(key,_,_) -> toggle item key
            | _ -> ()
        // A setting's row in the palette, opened by a key of its own, as a group's choices are.
        for item in SettingsCatalog.all |> List.filter SettingRows.takesKey do
            let asks =
                item.id="switch-tabs-by-number" || item.id=SettingRows.presetId ||
                (match item.binding with Choice _ | Number _ | Colour -> true | Text(key,_) -> key="numberLeaderKeys" | _ -> false)
            { plain (SettingRows.commandId item) item.text SettingsCommands (fun _ -> SettingRows.available item) ignore
                with listed=false; chooses=asks; run=fun _ -> SettingRows.run item }
        // Each screen edge's scroll and each corner, set from the palette as on the Mouse Gestures
        // page: to nothing, a command or one of the user's programs.
        for id,text,slot in screenTriggerSettings do
            let read table = MouseTriggers.action table slot
            let write table next = MouseTriggers.setAction table slot next
            { choosing id text SettingsCommands always (fun _ -> triggerOptions id (tr text.caption) read write)
                with current=fun _ -> match read (triggersNow()) with Some action -> triggerText.Value action | None -> tr Strings.MouseGestures.noAction }
        plain "open-system-screenshot" Strings.Commands.systemScreenshot AppCommands always (fun _ ->
            try Diagnostics.Process.Start(Diagnostics.ProcessStartInfo("ms-screenclip:",UseShellExecute=true)) |> ignore
            with error -> Notice.error (tr Strings.Commands.systemScreenshot.caption) error.Message)
        plain "refresh-windows" Strings.Commands.refreshWindows AppCommands always (fun _ -> Services.program.refresh())
        plain "exit" Strings.Commands.exit AppCommands always (fun _ -> Services.program.shutdown()) ]
    let find id = all |> List.tryFind(fun command -> command.id=id)

    /// An existing separate binding stays editable until the user clears it.
    let forPalette _ =
        all |> List.filter(fun command ->
            command.listed || (List.contains command.id focusAliases &&
                Services.tryGet<IProgram>() |> Option.exists(fun program -> program.getHotKey command.id<>0)))
    /// Starts a program of the user's, from a shortcut, the palette or a gesture, saying why not
    /// when it cannot.
    let runProgramWith launch (name:string) (target:string) (args:string) (hidden:bool) =
        match launch target args hidden with
        | Result.Ok() -> ()
        | Result.Error message ->
            Notice.error (CustomCommands.displayName name target) (message |> Option.defaultWith(fun () -> tr Strings.MouseGestures.needTarget))
    let runProgram = runProgramWith CustomCommands.tryExecute
    let runProgramFromShortcut origin = runProgramWith (CustomCommands.tryExecuteFromShortcut origin)
    let customGestureCommands() =
        match Services.tryGet<IProgram>() with
        | Some program -> program.customCommands()
        | None -> []

    /// Keep only the ID in settings so edits also reach existing bindings.
    let resolveGestureAction = function
        | GestureCommand id as action when id.StartsWith("custom:",StringComparison.Ordinal) ->
            customGestureCommands() |> List.tryFind(fun c -> CustomCommands.key c=id)
            |> Option.map(fun c -> GestureRun(c.target,c.args,c.hidden,c.name,c.autofill))
            |> Option.defaultValue action
        | action -> action

    /// What a gesture action does, in words: the command's name, the keys', or the program's.
    let gestureActionText (action:GestureAction) =
        match resolveGestureAction action with
        | GestureCommand id when id.StartsWith("custom:",StringComparison.Ordinal) -> tr Strings.MouseGestures.chooseCommand
        | GestureCommand id -> find id |> Option.map(fun command -> tr command.text.caption) |> Option.defaultValue id
        | GestureKeys(codes,name) -> MouseGesturePresets.keysName codes name
        | GestureRun(target,_,_,name,_) -> CustomCommands.displayName name target
    /// What a mouse gesture does, in words: the command's name, the keys', or the program's.
    let gestureAction (binding:GestureBinding) = gestureActionText binding.action
    let gestureScoreRows name scores =
        scores |> List.truncate 2 |> List.mapi(fun index (distance,binding) ->
            binding,sprintf "%d. %s · %.1f%%" (index+1) (name binding) (100.0 * max 0.0 (1.0-distance)))
    let gestureSummary name minimum result matched scores =
        match matched,scores with
        | Some binding,_ -> name binding
        | None,(best,_)::_ when not (MouseGestures.meetsSimilarity minimum best) -> tr (Strings.MouseGestures.lowMatch minimum)
        | None,_::_::_ when result=Unrecognized -> tr Strings.MouseGestures.ambiguousMatch
        | _ -> tr Strings.MouseGestures.trialMiss
    /// The commands a mouse gesture can run: those listed that run at once, as a key would.
    let forGestures() = all |> List.filter(fun command -> command.listed && not command.chooses)
    do
        triggerText.Value <- gestureActionText
        triggerTargets.Value <- fun () ->
            [ for command in forGestures() -> tr command.text.caption,GestureCommand command.id
              for custom in customGestureCommands() ->
                  CustomCommands.displayName custom.name custom.target,GestureCommand(CustomCommands.key custom) ]
    /// These follow the window across groups, but must not follow a reused HWND.
    let private tabIcons = Collections.Generic.Dictionary<IntPtr,ChoiceHistory<string option>>()
    let private tabColors = Collections.Generic.Dictionary<IntPtr,ChoiceHistory<TabColorChoice option * TabColorChoice option * (string * TabColorChoice option) * TabColorChoice option * IntPtr>>()
    let forgetChoiceHistory hwnd =
        tabIcons.Remove hwnd |> ignore
        tabColors.Remove hwnd |> ignore
    let private historyFor (table:Collections.Generic.Dictionary<IntPtr,ChoiceHistory<'a>>) hwnd =
        match table.TryGetValue hwnd with
        | true,history -> history
        | _ ->
            let history = ChoiceHistory<'a>()
            table.[hwnd] <- history
            history
    let private toggleTabColor hwnd color =
        onGroup (fun group ->
            let path = processPath hwnd
            let original = Services.program.getTabColorOverride hwnd
            let remembered = AppTabColors.colorOf path
            let title = TabTitleColors.editableTitle hwnd
            let kept = Services.program.getGroupColor hwnd
            let restore (before,appColor,(titleThen,titleColor),groupColor,owner) =
                if remembered=Some color && Option.isSome appColor then AppTabColors.save path appColor
                // The title pressed on: the window may show another by now.
                if Option.isSome titleColor && TabTitleColors.colorOf titleThen=Some color then
                    TabTitleColors.save titleThen titleColor
                if kept=Some color && Option.isSome groupColor && owner=group.hwnd then
                    Services.program.setGroupColor(hwnd,groupColor)
                group.run(SetTabColor(hwnd,before))
            (historyFor tabColors hwnd).Toggle(Theme.formatTabColor color,(original=Some color),
                (original,remembered,(title,TabTitleColors.colorOf title),kept,group.hwnd),(fun () -> setTabColor hwnd color),restore)) hwnd

    /// A shortcut acts on the foreground window and the current appearance, never on
    /// the preview or window captured when the shortcut was recorded.
    let private fixedChoices,libraryChoices =
        let parents = all |> List.map(fun command -> command.id,command) |> Map.ofList
        let direct parentId key label run =
            let parent = parents.[parentId]
            { parent with id=key; shortcut=Some key; listed=false; chooses=false; choiceLabels=[]
                          text={ parent.text with caption=both parent.text.caption label }
                          current=(fun _ -> ""); run=run }
        let presetHistory = ChoiceHistory<string>(),ChoiceHistory<string>()
        let setting (item:SettingDefinition) options =
            let parent = SettingRows.commandId item
            // Only the previous value's key survives the press. Rebuild its action
            // so restoring a preset keeps subsequent edits and the current theme.
            let light,dark =
                if item.id=SettingRows.presetId then presetHistory else ChoiceHistory<string>(),ChoiceHistory<string>()
            [ for stored,label in options do
                let key = ChoiceShortcut.key item.id stored
                yield direct parent key label (finished (fun hwnd ->
                    let result =
                        if item.id=SettingRows.presetId then Choose(SettingRows.presetChoices true)
                        else parents.[parent].run hwnd
                    match result with
                    | Choose choices ->
                        let apply next =
                            choices |> List.tryFind(fun option -> option.shortcutKey=Some next)
                            |> Option.iter(fun option -> option.run() |> ignore)
                        let current = choices |> List.tryPick(fun option -> if option.detail="✓" then option.shortcutKey else None)
                        match current,choices with
                        | Some selected,[a;b] when selected=key ->
                            (if a.shortcutKey=Some key then b else a).run() |> ignore
                        | Some selected,_ ->
                            let history = if item.id=SettingRows.presetId && ThemeService.currentIsDark() then dark else light
                            history.Toggle(key,(selected=key),selected,(fun () -> apply key),apply)
                        | _ -> apply key
                    | _ -> ())) ]
        // Read and change on the group STA in one turn, even before opening the
        // palette for the first time or on two quick consecutive presses.
        let group id key options toggle =
            let histories = Runtime.CompilerServices.ConditionalWeakTable<WindowGroup,ChoiceHistory<'a>>()
            [ for label,value in options do
                let name = key value
                yield direct id name label (finished (onGroup (fun group ->
                    match group with
                    | :? GroupInfo as info ->
                        info.invokeGroup(fun () ->
                            let g = info.group
                            if not g.windows.items.isEmpty then
                                let history = histories.GetValue(g,fun _ -> ChoiceHistory())
                                toggle g history name value)
                        readAgain group
                    | _ -> ()))) ]
        let border id key options field command =
            group id key options (fun g history name value ->
                let before = g.borderStyle
                let set v = g.run(command v)
                let restore (style,inherited) =
                    set (field style)
                    // Only relinquish the override if no other field was edited.
                    if inherited && g.borderStyle=style then g.run UseGlobalBorder
                history.Toggle(name,(field before=value),(before,g.borderOverrideStyle.IsNone),(fun () -> set value),restore))
        let groupIcons = Runtime.CompilerServices.ConditionalWeakTable<IGroup,ChoiceHistory<string option>>()
        let themeOptions (theme:TabThemeDefinition) =
            [ for key in ThemeRegistry.choiceKeys theme ->
                key,(if key=theme.id then theme.name else both theme.name Strings.Themes.alternate) ]
        let userThemes() =
            setting (SettingsCatalog.find SettingRows.presetId)
                [for file in ThemeRegistry.files() do yield! themeOptions file.definition]
        [ for item in SettingsCatalog.all |> List.filter SettingRows.takesKey do
              let options =
                  match item.binding with
                  | Choice(_,values,_) -> List.zip values (SettingsCatalog.choiceLabels item.id)
                  | _ when item.id="switch-tabs-by-number" ->
                      List.zip SettingRows.numberKeyValues (SettingRows.numberKeyOptions() |> List.map fst)
                  | _ when item.id=SettingRows.presetId ->
                      [ for theme in TabThemeBuiltins.withLegacy do yield! themeOptions theme
                        yield ThemePresets.customKey,Strings.Appearance.custom
                        yield ThemeRegistry.alternateKey ThemePresets.customKey,both Strings.Appearance.custom Strings.Themes.alternate ]
                  | _ -> []
              if not options.IsEmpty then yield! setting item options
          for id,label,commands,_ in groupDefaults do
              // The original border shortcut is already registered as a hidden command.
              if id<>"group-border-inherit" then
                  yield direct "group-defaults" id label (finished (applyGroupDefaults commands))
          yield! group "group-tab-position" (groupKey "group-tab-position") positions (fun g history key dock ->
              let set value = g.run(SetTabDock value)
              history.Toggle(key,(g.ts.dock=dock),g.ts.dockChoice,(fun () -> set dock),g.ts.restoreDock))
          yield! group "group-tab-alignment" (groupKey "group-tab-alignment") horizontalAlignments (fun g history key alignment ->
              let ts = g.ts
              let current = ts.getAlignment(if ts.isVertical then TabUp else ts.direction)
              let saved = g.appPathOf g.topWindow |> Option.bind(fun path -> AppTabPositions.tryFind path |> Option.map(fun pos -> path,pos))
              let restore (choices,position,app) =
                  ts.restoreAlignment(choices,position)
                  app |> Option.iter(fun (path,pos) -> if (AppTabPositions.tryFind path).IsNone then AppTabPositions.remember path pos)
              history.Toggle(key,(ts.position.IsNone && current=alignment),(ts.alignmentChoices,ts.position,saved),
                             (fun () -> g.run(SetTabAlignment alignment)),restore))
          yield! group "group-auto-hide" (groupKey "group-auto-hide") autoHides (fun g history key mode ->
              let current = g.menuChoices.autoHideMode
              let restore = function Some value -> g.run(SetAutoHide value) | None -> g.bb.clear "autoHideMode"
              history.Toggle(key,(current=Some mode),current,(fun () -> g.run(SetAutoHide mode)),restore))
          yield! border "group-border-width" (groupKey "group-border-width") GroupBorder.widths (fun b -> b.width) SetGroupBorderWidth
          yield! border "group-border-radius" (groupKey "group-border-radius") GroupBorder.radii (fun b -> b.radius) SetGroupBorderRadius
          yield! border "group-border-opacity" (groupKey "group-border-opacity") GroupBorder.opacities (fun b -> b.opacity) SetGroupBorderOpacity
          yield! border "group-border-color" borderColorKey GroupBorder.colors (fun b -> b.color) SetGroupBorderColor
          for index in Theme.tabColorOrder do
              yield direct "tab-color" (groupKey "tab-color" index) Strings.Settings.tabColorNames.[index]
                        (finished (fun hwnd -> toggleTabColor hwnd (PaletteColor index)))
          for path,label in TabIconChoices.windows do
              yield direct "tab-icon" (ChoiceShortcut.key "tab-icon" path) label (finished (onTab (fun g hwnd ->
                  let current = Services.program.getTabIcon hwnd
                  let set value = g.run(SetTabIcon(hwnd,value))
                  (historyFor tabIcons hwnd).Toggle(path,(current=Some path),current,(fun () -> set (Some path)),set))))
              yield direct "change-group-icon" (ChoiceShortcut.key "change-group-icon" path) label (finished (fun hwnd ->
                  onGroup (fun g ->
                      let current = Services.program.groupIcon hwnd
                      let set value = Services.program.setGroupIcon(hwnd,value)
                      (groupIcons.GetValue(g,fun _ -> ChoiceHistory())).Toggle(path,(current=Some path),current,(fun () -> set (Some path)),set)) hwnd))
          for id,_,slot in screenTriggerSettings do
              let history = ChoiceHistory<GestureAction option>()
              let bind target label action =
                  direct id (ChoiceShortcut.key id target) label (finished (fun _ ->
                      let table = triggersNow()
                      let current = MouseTriggers.action table slot
                      let set next = Services.settings.setValue("mouseTriggers",box (MouseTriggers.setAction table slot next))
                      history.Toggle(target,(current=action),current,(fun () -> set action),set)))
              yield bind "none" Strings.MouseGestures.noAction None
              for command in forGestures() do
                  yield bind command.id command.text.caption (Some(GestureCommand command.id)) ],userThemes
    let choiceCommands() = libraryChoices() @ fixedChoices
    let shortcutCommands() = all @ choiceCommands()
    /// Most values have no binding. Avoid registering or writing thousands of empty shortcuts.
    let boundChoices getHotKey = choiceCommands() |> List.filter(fun command -> getHotKey command.id<>0)
    let private byKey = all @ fixedChoices |> List.choose(fun command -> command.shortcut |> Option.map(fun key -> key,command)) |> Map.ofList

    /// What a command is called for the window in front: pinning says which way it goes.
    let textFor (command:Command) (hwnd:IntPtr) =
        if command.id="pin-tab" && PinnedTabs.contains hwnd then Strings.Commands.unpinTab
        // With the tabs in a column, the tabs after one are below it.
        elif command.id="close-tabs-after" && (shownChoices hwnd |> Option.exists(fun shown -> shown.dock=TabDockLeft || shown.dock=TabDockRight)) then
            { command.text with caption=Strings.TabMenu.closeBelow }
        else command.text
    /// The command a shortcut key belongs to.
    let byShortcut key =
        match Map.tryFind key byKey with
        | None when key.StartsWith(ChoiceShortcut.key SettingRows.presetId "",StringComparison.Ordinal) ->
            libraryChoices() |> List.tryFind(fun command -> command.id=key)
        | command -> command
    let categoryOf key = byShortcut key |> Option.map(fun command -> command.category)
    /// Where a key is held, by its registration's name: a window shortcut's, which brings a window
    /// from anywhere, everywhere.
    let scopeOf key = byShortcut key |> Option.map(fun command -> command.scope) |> Option.defaultValue Everywhere
    /// Where a category's commands are listed, in the palette's order.
    let categories = [TabCommands;GroupCommands;SplitCommands;WorkspaceCommands;SettingsCommands;AppCommands]
    /// The actions chosen last from the palette, the latest first, kept in the settings file: a
    /// command by its id, a setting as "setting:" and its id.
    let recentActions() =
        match Services.settings.root.["recentActions"] with
        | :? Bemo.Json.JArray as items -> items |> Seq.choose(fun item -> match item with :? Bemo.Json.JValue as value -> Some(string value) | _ -> None) |> List.ofSeq
        | _ -> []
    /// As the palette lists commands while nothing is typed: the ones chosen last first, the latest
    /// first, then by category, each in the order defined.
    let inPaletteOrder (commands:Command list) =
        let recents = recentActions()
        commands |> List.sortBy(fun command ->
            match List.tryFindIndex ((=) command.id) recents with
            | Some index -> index,0
            | None -> recents.Length,List.findIndex ((=) command.category) categories)
    /// The command, other than the one on `key`, whose shortcut is `code`.
    let holder (getHotKey:string -> int) key code =
        if code=0 then None
        else shortcutCommands() |> List.tryFind(fun other -> match other.shortcut with Some k -> k<>key && getHotKey k=code | None -> false)
    /// Keys the palette and the window search take inside them, set as shortcuts are but never
    /// registered for the whole desktop.
    let listKeys = ["listNext";"listPrevious"]
    let private listKeyName key =
        SettingsCatalog.all |> List.tryPick(fun item -> match item.binding with Shortcut(k,_) when k=key -> Some(tr item.text.caption) | _ -> None)
    /// What has `code` besides `key`: a command, or a key of the lists, which a shortcut for the
    /// whole desktop would take from them. A key pressed for `key` is meant for it, so the holder
    /// gives it up: `setHotKey` sets a command's key, `setListKey` a list's.
    let holderOf (getHotKey:string -> int) (setHotKey:string -> int -> bool) (setListKey:string -> int -> unit) key code =
        match holder getHotKey key code with
        | Some command ->
            let other = command.shortcut.Value
            Some { name=tr command.text.caption; key=other
                   release=(fun () -> setHotKey other 0 |> ignore); restore=(fun () -> setHotKey other code |> ignore) }
        | None when code=0 -> None
        | None ->
            listKeys |> List.tryFind(fun k -> k<>key && getHotKey k=code) |> Option.bind(fun other ->
                listKeyName other |> Option.map(fun name ->
                    { name=name; key=other; release=(fun () -> setListKey other 0); restore=(fun () -> setListKey other code) }))
    /// Any holder of `code` besides `key`, including shortcuts bound to windows or groups.
    let anyHolderOf key code =
        match holderOf Services.program.getHotKey Services.program.setHotKey Services.settings.setHotKey key code with
        | Some holder -> Some holder
        | None when code=0 -> None
        // A program of the user's is not held from itself.
        | None -> Services.program.shortcutHolder code |> Option.filter(fun holder -> key="" || holder.key<>key)
