namespace Bemo
open System

/// The palette's pages beside the windows: the actions, which are the commands and the
/// settings as one list, and the saved workspaces. Each row is found by its text in every
/// language, and sits with its kind: a command's category, a setting's page.
module CommandPalette =
    open SettingRows
    let private words (texts:LocalizedText list) (extra:string list) =
        (texts |> List.collect Localization.all) @ extra |> List.filter((<>) "") |> List.distinct |> List.map SearchText.key
    let private row index (caption:LocalizedText) texts extra group =
        { hwnd=IntPtr(index+1); title=tr caption; names=Localization.all caption; program=""; keywords=words texts extra; keys=[]; group=group; recency=index; desktop="" }
    /// What has a key besides `key`, which gives it up as the Shortcuts page's boxes do.
    let holderOf key code = Commands.anyHolderOf key code
    /// Setting a command's shortcut from its row, as the Shortcuts page does.
    let assignment (command:Command) =
        command.shortcut |> Option.map ShortcutAssignment.forKey
    /// A key of the lists, kept in the settings as the box reads it.
    let private listKey key = Services.settings.hotKey key |> Option.defaultValue (SettingsCatalog.shortcutDefault key)
    let private shortcutText (command:Command) =
        command.shortcut |> Option.map(fun key -> SettingsShortcut.text (Services.program.getHotKey key)) |> Option.defaultValue ""
    /// The hidden command that opens a setting's row, which its shortcut is kept for.
    let private (|SettingCommand|_|) (item:SettingDefinition) = Commands.find (SettingRows.commandId item)
    let private settingKey item = match item with SettingCommand command -> shortcutText command | _ -> ""
    /// One row of the actions page: a command, a user-defined program/command, or a setting the
    /// commands do not already stand for.
    type private Action =
        | ACommand of Command
        | ACustom of CustomCommand
        /// A setting that is on or off, with its key and the command that turns it.
        | ASwitch of SettingDefinition * string * Command
        /// A setting with a few values, with its key and values: chosen in place from a list.
        | AChoice of SettingDefinition * string * string list
        /// Any other setting: a size or the leader keys, typed in the box; a colour, picked in the
        /// colour box; a page, opened in the settings window.
        | ASetting of SettingDefinition
        /// Switching tabs by number: off, or the key held with 1–9, as the Shortcuts page offers
        /// it, though two settings keep it.
        | ANumberKeys of SettingDefinition
    /// The commands in their categories, then the settings by page: a setting that is on or off
    /// as a switch, turned in place; the settings catalog's shortcut entries are commands already.
    let private actions active =
        let commands = Commands.forPalette active |> List.map ACommand
        let customs =
            match Services.tryGet<IProgram>() with
            | Some program -> program.customCommands() |> List.map ACustom
            | None -> []
        let pages = [GeneralSettings;AppearanceSettings;HotKeySettings;MouseGestureSettings;ProgramSettings;LayoutSettings;DiagnosticsSettings]
        let settings =
            pages |> List.collect(fun page ->
                SettingsCatalog.all |> List.filter(fun item -> item.page=page) |> List.choose(fun item ->
                    match item.binding with
                    | _ when item.id="switch-tabs-by-number" -> Some(ANumberKeys item)
                    // Its modifier is one of the three above.
                    | _ when item.id="number-shortcut" -> None
                    // The lists' own keys, set here and nowhere else; the commands' are with them.
                    | Shortcut(key,_) when List.contains key Commands.listKeys -> Some(ASetting item)
                    | Shortcut _ -> None
                    | Toggle(key,_,_) -> Commands.find ("toggle-"+item.id) |> Option.map(fun command -> ASwitch(item,key,command))
                    | Choice(key,values,_) -> Some(AChoice(item,key,values))
                    | _ -> Some(ASetting item)))
        commands @ customs @ settings
    /// How an action is remembered among the recent ones: a command's id, or a setting's.
    let private recentKey action =
        match action with
        | ACommand command -> command.id
        | ACustom command -> "custom:"+command.id
        | ASwitch(_,_,command) -> command.id
        | AChoice(item,_,_) | ASetting item | ANumberKeys item -> "setting:"+item.id
    let private recentLimit = 8
    let recent() = Commands.recentActions()
    let remember (key:string) =
        let next = key :: (recent() |> List.filter((<>) key)) |> List.truncate recentLimit
        let root = Services.settings.root
        root.["recentActions"] <- Bemo.Json.JArray(next |> List.map box |> Array.ofList)
        Services.settings.root <- root
    let actionsPage (active:IntPtr) =
        let listed = actions active |> Array.ofList
        // The recent ones first while nothing is typed, and ahead of equal matches after.
        let recents = recent()
        let rank action = match List.tryFindIndex ((=) (recentKey action)) recents with Some index -> index | None -> recentLimit
        let action (chosen:TabSearchEntry) = listed.[int chosen.hwnd-1]
        // Each row's right end as last worked out: a shortcut's text reads the settings file,
        // too slow for every row at every keystroke. Forgotten for a setting as it turns.
        let asides = Collections.Generic.Dictionary<IntPtr,PaletteAside>()
        let group action =
            match action with
            | ACommand command -> List.findIndex ((=) command.category) Commands.categories
            | ACustom _ -> List.findIndex ((=) AppCommands) Commands.categories
            | ASwitch(item,_,_) | AChoice(item,_,_) | ASetting item | ANumberKeys item -> Commands.categories.Length+(match item.page with GeneralSettings -> 0 | AppearanceSettings -> 1 | HotKeySettings -> 2 | MouseGestureSettings -> 3 | ProgramSettings -> 4 | LayoutSettings -> 5 | DiagnosticsSettings -> 6)
        let customText (command:CustomCommand) =
            let title = CustomCommands.displayName command.name command.target
            let same (value:string) = Localization.literal value
            { caption=same title; description=same command.target; keywords=same (command.target+" "+command.args) }
        let text action =
            match action with
            | ACommand command -> Commands.textFor command active
            | ACustom command -> customText command
            | ASwitch(item,_,_) | AChoice(item,_,_) | ASetting item | ANumberKeys item -> item.text
        // The value it shows at the right is found as its name is: a style, a size, a colour's code.
        let shownValue action =
            try
                match action with
                | AChoice(item,key,values) -> choiceNow item key values
                | ANumberKeys _ -> numberKeyLabel()
                // What a choosing command is set to, as a group's side or a corner's action.
                | ACommand command -> command.current active
                | ASetting item ->
                    match item.binding with
                    | _ when item.id=presetId -> presetNow()
                    | Number _ -> string (Services.settings.getValue item.id :?> int)
                    | Text(key,_) -> Services.settings.getValue key :?> string
                    | Colour -> hex (colorNow item.id)
                    | _ -> ""
                | _ -> ""
            with _ -> ""
        // Its key, so a key typed finds what has it, as "ctrl+alt+t" finds Switch windows.
        let keyText action =
            match action with
            | ACommand command | ASwitch(_,_,command) -> shortcutText command
            | ACustom command -> SettingsShortcut.text command.code
            | ASetting { binding=Shortcut(key,_) } -> SettingsShortcut.text (listKey key)
            | AChoice(item,_,_) | ASetting item | ANumberKeys item -> settingKey item
        let extra action =
            (match action with
             | ACommand {id="manage-tags"} -> "manage-tags"::"edit-tags"::Localization.all Strings.Tags.edit.caption
             | ACommand command -> [command.id]
             | ACustom command -> [command.target;command.args]
             | ASwitch(item,_,_) | AChoice(item,_,_) | ASetting item | ANumberKeys item -> [SettingsCatalog.storageKey item])
            @ [shownValue action]
        { scope=ActionScope; caption=tr Strings.TabSearch.actions; prompt=tr Strings.TabSearch.actionPrompt
          noMatches=tr Strings.TabSearch.noActions; noEntries=tr Strings.TabSearch.noActions; glyph=NoGlyph; icons=(fun _ -> [])
          entries=listed |> Array.mapi(fun index action ->
                      let text = text action
                      let recency = rank action
                      let key = (keyText action).ToLowerInvariant()
                      let options =
                          match action with
                          | ACommand command -> command.choiceLabels
                          | AChoice(item,_,_) -> choiceLabels item
                          | ASetting item when item.id=presetId ->
                              [ yield Strings.Appearance.custom
                                yield Strings.Appearance.light
                                yield Strings.Appearance.dark
                                for theme in ThemeRegistry.all() do yield! ThemeRegistry.searchLabels theme ]
                          | ANumberKeys _ -> numberKeyOptions() |> List.map fst
                          | _ -> []
                      { row index text.caption (text.caption::text.keywords::text.description::options) (extra action)
                            (if recency<recentLimit then -1 else group action)
                        with recency=recency*listed.Length+index; keys=(if key="" then [] else [key]) })
                  |> Array.sortBy(fun entry -> entry.recency) |> List.ofArray
          choose=(fun chosen ->
              remember (recentKey (action chosen))
              // What its row shows at the right is worked out again once the value is set from it:
              // kept, going back showed the value from before.
              let forget () = asides.Remove chosen.hwnd |> ignore
              let fresh outcome =
                  match outcome with
                  | Ask question -> Ask { question with accept=fun typed -> let refused = question.accept typed in forget(); refused }
                  | Choose options ->
                      Choose [ for option in options ->
                                 { option with run=(fun () -> let next = option.run() in forget(); next)
                                               preview=option.preview |> Option.map(fun show -> fun () -> show(); forget())
                                               undo=option.undo |> Option.map(fun back -> fun () -> back(); forget()) } ]
                  | other -> other
              match action chosen with
              // A command with a state is a switch: turned here, the palette staying up to show it.
              | ACommand command when (command.state active).IsSome -> command.run active |> ignore; Stay
              | ACommand command -> command.run active
              | ACustom command ->
                  Commands.runProgram command.name command.target command.args command.hidden
                  Done
              | ANumberKeys item -> fresh (SettingRows.run item)
              | ASwitch(_,_,command) -> command.run active |> ignore; asides.Remove chosen.hwnd |> ignore; Stay
              | AChoice(item,_,_) -> fresh (SettingRows.run item)
              // A key of the lists recorded over its row; what a Support page button does, done
              // here; anything else as its own shortcut does it.
              | ASetting item ->
                  let guarded action =
                      try action() with error -> Alert.show AlertKind.Warning (tr Strings.Common.operationFailed) error.Message
                  match item.binding,item.id with
                  // A key of the lists: recorded over its row, as Enter starts there.
                  | Shortcut _,_ -> Stay
                  | _,"settings-location" -> guarded SettingsFile.showInFolder; Done
                  | _,"settings-backup" ->
                      Choose [ for caption,action in [Strings.General.export,SettingsFile.export;Strings.General.import,SettingsFile.import] ->
                                 { label=tr caption; detail=""; swatch=None; shortcutKey=None; templateTargets=[]; windows=[]; run=(fun () -> guarded (fun () -> action null); Done); preview=None; undo=None; concealed=true } ]
                  | _,"settings-reset" -> guarded (fun () -> SettingsFile.reset null); Done
                  | _ -> fresh (SettingRows.run item))
          // A key set here is shown from then on: the row's right end, kept, is worked out again.
          shortcut=(fun chosen ->
              match action chosen with
              // A setting's row by the command that opens it, as a switch's is the one that turns it.
              | ACommand command | ASwitch(_,_,command)
              | (AChoice(SettingCommand command,_,_) | ASetting(SettingCommand command) | ANumberKeys(SettingCommand command)) ->
                  // Taken, the key may have come from another row, which shows it no longer.
                  assignment command |> Option.map(fun given ->
                      { given with set=fun code ->
                                       let taken = given.set code
                                       if taken then asides.Clear()
                                       taken })
              | ACustom command ->
                  let latest() = Services.program.customCommands() |> List.tryFind(fun c -> c.id=command.id) |> Option.defaultValue command
                  Some { current=(latest()).code
                         usedBy=Commands.anyHolderOf (CustomCommands.key command)
                         set=fun code ->
                             let taken = Services.program.saveCustomCommand { latest() with code=code }
                             if taken then asides.Clear()
                             taken
                         inList=false }
              // A key of the lists: kept in the settings, never for the whole desktop.
              | ASetting { binding=Shortcut(key,_) } ->
                  Some { current=listKey key
                         usedBy=holderOf key
                         set=fun code -> Services.settings.setHotKey key code; asides.Clear(); true
                         inList=true }
              | AChoice _ | ASetting _ | ANumberKeys _ -> None)
          dimmed=(fun chosen -> match action chosen with ACommand command -> not (command.enabled active) | ASetting item -> not (SettingRows.available item) | _ -> false)
          invalidateShortcuts=asides.Clear
          assignOnEnter=(fun chosen -> match action chosen with ASetting { binding=Shortcut _ } -> true | _ -> false)
          aside=(fun _ chosen ->
              match action chosen,asides.TryGetValue chosen.hwnd with
              // A group's value comes in from its own thread after the rows are listed: not kept.
              | ACommand command,_ when (command.state active).IsSome ->
                  { detail=""; switch=command.state active; swatch=None; shortcut=shortcutText command; dropdown=false; small=false }
              | ANumberKeys item,_ ->
                  { detail=numberKeyLabel(); switch=None; swatch=None; shortcut=settingKey item; dropdown=true; small=false }
              | ACommand command,_ when command.current active<>"" ->
                  { detail=command.current active; switch=None; swatch=None; shortcut=shortcutText command; dropdown=true; small=false }
              | _,(true,aside) -> aside
              | _ ->
                  let aside =
                      match action chosen with
                      | ACommand command -> { detail=""; switch=None; swatch=None; shortcut=shortcutText command; dropdown=false; small=false }
                      | ACustom command ->
                          let current = Services.program.customCommands() |> List.tryFind(fun c -> c.id=command.id) |> Option.defaultValue command
                          { detail=tr Strings.MouseGestures.runKind; switch=None; swatch=None; shortcut=SettingsShortcut.text current.code; dropdown=false; small=true }
                      | ASwitch(_,key,command) -> { detail=""; switch=Some(Services.settings.getValue key :?> bool); swatch=None; shortcut=shortcutText command; dropdown=false; small=false }
                      | AChoice(item,key,values) -> { detail=choiceNow item key values; switch=None; swatch=None; shortcut=settingKey item; dropdown=true; small=false }
                      | ANumberKeys item -> { detail=numberKeyLabel(); switch=None; swatch=None; shortcut=settingKey item; dropdown=true; small=false }
                      | ASetting item ->
                          match item.binding with
                          // Its presets listed in place, as a choice setting's values are.
                          | _ when item.id=presetId -> { detail=presetNow(); switch=None; swatch=None; shortcut=settingKey item; dropdown=true; small=false }
                          | Number _ -> { detail=string (Services.settings.getValue item.id :?> int); switch=None; swatch=None; shortcut=settingKey item; dropdown=false; small=false }
                          | Text(key,_) -> { detail=Services.settings.getValue key :?> string; switch=None; swatch=None; shortcut=settingKey item; dropdown=false; small=false }
                          | Colour -> let color = colorNow item.id in { detail=hex color; switch=None; swatch=Some color; shortcut=settingKey item; dropdown=false; small=false }
                          // Its key beside its name, as a command's.
                          | Shortcut(key,_) -> { detail=""; switch=None; swatch=None; shortcut=SettingsShortcut.text (listKey key); dropdown=false; small=false }
                          | _ ->
                              // Where the settings window opens on it; nothing for a row run here, or
                              // for the page itself.
                              let page = tr (SettingsCatalog.searchContext item)
                              let shown = not (runsInPlace.Contains item.id) && page<>tr item.text.caption
                              { detail=(if shown then page else ""); switch=None; swatch=None; shortcut=settingKey item; dropdown=false; small=true }
                  asides.[chosen.hwnd] <- aside
                  aside)
          // A command acts on the window in front, which the palette stands clear of, and a
          // settings page comes up in its place; a setting turned, typed or picked leaves the
          // palette where it is, as does a command that only lists its choices: hidden and shown
          // again for them, the palette flickered.
          concealed=fun chosen ->
              match action chosen with
              | ACommand command -> not command.chooses && (command.state active).IsNone
              | ACustom _ -> true
              | ASetting item ->
                  match item.binding with
                  | _ when item.id=presetId -> false
                  | Number _ | Colour | Shortcut _ -> false
                  | Text(key,_) when key="numberLeaderKeys" -> false
                  | _ -> true
              | _ -> false
          hideOnChoose=false }
