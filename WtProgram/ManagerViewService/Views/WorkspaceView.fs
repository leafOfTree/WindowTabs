namespace Bemo
open System
open System.Collections.Generic
open System.Drawing
open System.Windows.Forms

type RestoreState =
    | Restored
    | NotFound
    | Failed

/// A small filled circle with a tick, ! or x in the Windows 11 status colours; grey when no
/// window is in that state.
type RestoreMark(state:RestoreState, active:bool) as this =
    inherit Control()
    do
        this.Size <- Size(Dpi.scale 18,Dpi.scale 18)
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint,true)
    member _.State = state
    member _.Active = active
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let fill,ink =
            if not active then p.disabledText,p.background
            else
                match state with
                | Restored -> p.success,p.onStatus
                | NotFound -> p.warning,p.onStatus
                | Failed -> p.error,p.onStatus
        let g = e.Graphics
        g.Clear(this.BackColor)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        g.PixelOffsetMode <- Drawing2D.PixelOffsetMode.Half
        let size = let s = Dpi.scale 16 in s-s%2
        let stroke = let s = max 2 (Dpi.scale 2) in s-s%2
        let left,top = (this.Width-size)/2,(this.Height-size)/2
        use circle = new SolidBrush(fill)
        g.FillEllipse(circle,left,top,size,size)
        let at (x:float32) (y:float32) = PointF(float32 left+float32 size*x,float32 top+float32 size*y)
        use pen = new Pen(ink,float32 stroke,StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round,LineJoin=Drawing2D.LineJoin.Round)
        match state with
        | Restored -> g.DrawLines(pen,[|at 0.29f 0.52f;at 0.44f 0.67f;at 0.72f 0.37f|])
        | NotFound ->
            g.DrawLine(pen,at 0.5f 0.27f,at 0.5f 0.54f)
            use dot = new SolidBrush(ink)
            let centre = at 0.5f 0.73f
            let r = float32 stroke*0.6f
            g.FillEllipse(dot,centre.X-r,centre.Y-r,r*2.0f,r*2.0f)
        | Failed ->
            g.DrawLine(pen,at 0.34f 0.34f,at 0.66f 0.66f)
            g.DrawLine(pen,at 0.66f 0.34f,at 0.34f 0.66f)

/// The result of a restore: the workspace, how many windows are in each state with its mark,
/// then each window that was not found or failed, with its full title or error, wrapped.
/// It opens while the restored windows are still being placed and shown, so it stays on top
/// until it is closed. Automatic and on-demand launches share a single retry action.
type WorkspaceRestoreDialog(first:WorkspaceRestoreResult, ?launch:WorkspaceRestoreResult -> (WorkspaceRestoreResult -> unit) -> unit, ?autoLaunch:bool) as this =
    inherit Form()
    let mutable result = first
    let mutable launched = false
    let mutable layout : Control = null
    let states() = [Restored,result.restored,Strings.Workspaces.restoredState
                    NotFound,result.missing.Length,Strings.Workspaces.notFoundState
                    Failed,result.failed.Length,Strings.Workspaces.failedState]
    let width = Dpi.scale 460
    let indent = Dpi.scale 26
    let rec build() =
        let previous = layout
        let states = states()
        let table = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,
                                         Padding=Padding(Dpi.scale 24,Dpi.scale 20,Dpi.scale 24,Dpi.scale 20))
        table.Controls.Add(new Label(Text=result.workspace,AutoSize=true,UseMnemonic=false,Font=SettingsUi.sectionFont(),
                                     MaximumSize=Size(width,0),Margin=Padding(0,0,0,Dpi.scale 12),Anchor=AnchorStyles.None))
        let counts = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                         Margin=Padding.Empty,Anchor=AnchorStyles.None)
        // A state no window is in is left out; an empty workspace still shows its count of none.
        let shown = states |> List.filter(fun (_,count,_) -> count>0)
        let shown = if shown.IsEmpty then List.truncate 1 states else shown
        for i,(state,count,caption) in List.indexed shown do
            counts.Controls.Add(new RestoreMark(state,count>0,Anchor=AnchorStyles.Left,Margin=Padding(0,0,Dpi.scale 5,0)))
            // Labels pad their text on both sides; the caption moves back over that, next to its number.
            counts.Controls.Add(new Label(Text=string count,AutoSize=true,Font=SettingsUi.subsectionFont(),Anchor=AnchorStyles.Left,
                                          Tag=(if count=0 then "muted" else null),Margin=Padding.Empty))
            counts.Controls.Add(new Label(Text=tr caption,AutoSize=true,Anchor=AnchorStyles.Left,Tag="muted",
                                          Margin=Padding(-Dpi.scale 3,0,(if i<shown.Length-1 then Dpi.scale 22 else 0),0)))
        table.Controls.Add(counts)
        // Titles are often file paths with no spaces, which a label would cut off rather than wrap.
        let wrap (text:string) font = String.Join("\n",SettingsTextWrap.lines text font (width-indent-Dpi.scale 14))
        let details = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,
                                          WrapContents=false,Margin=Padding.Empty)
        let section state (items:(string*string) list) (hint:LocalizedText option) =
            if not items.IsEmpty then
                let heading = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                                  Margin=Padding(0,Dpi.scale (if details.Controls.Count=0 then 0 else 16),0,Dpi.scale 2))
                let _,_,caption = states |> List.find(fun (each,_,_) -> each=state)
                heading.Controls.Add(new RestoreMark(state,true,Anchor=AnchorStyles.Left,Margin=Padding(0,0,Dpi.scale 8,0)))
                heading.Controls.Add(new Label(Text=tr caption,AutoSize=true,Font=SettingsUi.subsectionFont(),Anchor=AnchorStyles.Left,Margin=Padding.Empty))
                details.Controls.Add(heading)
                hint |> Option.iter(fun text ->
                    details.Controls.Add(new Label(Text=wrap (tr text) this.Font,AutoSize=true,Tag="muted",Margin=Padding(indent,0,0,Dpi.scale 2))))
                for app,detail in items do
                    if app<>"" then
                        details.Controls.Add(new Label(Text=wrap app this.Font,AutoSize=true,UseMnemonic=false,Margin=Padding(indent,Dpi.scale 8,0,0)))
                    if detail<>"" then
                        details.Controls.Add(new Label(Text=wrap detail this.Font,AutoSize=true,UseMnemonic=false,Tag="muted",
                                                       Margin=Padding(indent,(if app="" then Dpi.scale 8 else 0),0,0)))
        section NotFound result.missing (Some Strings.Workspaces.notFoundHint)
        section Failed result.failed None
        let listed = details.Controls.Count>0
        // The summary is centred; the list reads from the left and, empty, still
        // keeps the dialog at its width.
        let holder = new Panel(Margin=Padding(0,(if listed then Dpi.scale 20 else 0),0,0))
        let scroll = new SettingsScrollBar(TabStop=false)
        let mutable offset = 0
        let maximum() = max 0 (details.Height-holder.ClientSize.Height)
        let apply value =
            offset <- max 0 (min (maximum()) value)
            details.Top <- -offset
            scroll.configure(maximum(),holder.ClientSize.Height,offset)
        let smooth = new SmoothScroller((fun () -> offset),(fun n -> max 0 (min (maximum()) n)),apply)
        holder.Controls.Add(details)
        holder.Controls.Add(scroll)
        scroll.BringToFront()
        scroll.changed.Add(smooth.jump)
        holder.SizeChanged.Add(fun _ ->
            scroll.Bounds <- Rectangle(holder.ClientSize.Width-scroll.Width,0,scroll.Width,holder.ClientSize.Height)
            apply offset)
        details.SizeChanged.Add(fun _ -> apply offset)
        holder.MouseWheel.Add(fun e ->
            smooth.by(SmoothScroller.wheelStep e.Delta holder.ClientSize.Height)
            match e with :? HandledMouseEventArgs as handled -> handled.Handled <- true | _ -> ())
        holder.Disposed.Add(fun _ -> (smooth :> IDisposable).Dispose())
        table.Controls.Add(holder)
        let buttons = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
                                          FlowDirection=FlowDirection.RightToLeft,Anchor=AnchorStyles.Right,Margin=Padding(0,Dpi.scale 24,0,0))
        let ok = SettingsUi.button (tr Strings.Common.ok)
        ok.Kind <- SettingsButtonKind.Primary
        ok.DialogResult <- DialogResult.OK
        ok.Margin <- Padding.Empty
        buttons.Controls.Add(ok)
        match launch with
        | Some start when not launched && not result.launchable.IsEmpty ->
            let apps = result.launchable.Length
            let button = SettingsUi.button (tr (Strings.Workspaces.launchApps apps))
            button.Name <- "launch-apps"
            button.Margin <- Padding(0,0,Dpi.scale 8,0)
            button.Click.Add(fun _ ->
                launched <- true
                button.Enabled <- false
                button.Text <- tr (Strings.Workspaces.launchingApps apps)
                start result (fun next ->
                    if not this.IsDisposed then
                        result <- next
                        build()))
            buttons.Controls.Add(button)
            if defaultArg autoLaunch false then this.Shown.Add(fun _ -> button.PerformClick())
        | _ -> ()
        table.Controls.Add(buttons)
        this.SuspendLayout()
        if not (isNull previous) then
            this.Controls.Remove(previous)
            previous.Dispose()
        layout <- table
        this.Controls.Add(table)
        // Measured once the labels have the dialog's font. Only a long list scrolls, so the
        // dialog and its OK button stay on the screen.
        let limit = min (Dpi.scale 560) (Screen.FromPoint(Cursor.Position).WorkingArea.Height*3/5)
        holder.Size <- Size(width,if listed then min limit (details.GetPreferredSize(Size.Empty).Height) else 0)
        this.AcceptButton <- ok
        this.CancelButton <- ok
        this.ResumeLayout()
        SettingsUi.apply this
        if this.Visible then ok.Focus() |> ignore
    do
        this.Text <- tr Strings.Workspaces.restoreTitle
        this.Font <- SettingsUi.bodyFont()
        this.FormBorderStyle <- FormBorderStyle.FixedDialog
        this.MaximizeBox <- false
        this.MinimizeBox <- false
        this.ShowIcon <- false
        this.ShowInTaskbar <- false
        this.TopMost <- true
        this.StartPosition <- FormStartPosition.CenterParent
        this.AutoSize <- true
        this.AutoSizeMode <- AutoSizeMode.GrowAndShrink
        this.KeyPreview <- true
        build()
        this.KeyDown.Add(fun e ->
            if e.Control && e.KeyCode=Keys.C then
                try Clipboard.SetText(this.Summary) with _ -> ()
                e.SuppressKeyPress <- true)
        ThemeBinding.watch this (fun () -> SettingsUi.apply this)
    /// The result shown now.
    member _.Result = result
    /// The whole result as plain text, for Ctrl+C.
    member _.Summary =
        let states = states()
        let line (app:string,detail:string) = "  " + String.concat " – " ([app;detail] |> List.filter((<>) ""))
        let section state items =
            if List.isEmpty items then []
            else
                let _,_,caption = states |> List.find(fun (each,_,_) -> each=state)
                "" :: tr caption :: List.map line items
        String.concat Environment.NewLine
            ([tr Strings.Workspaces.restoreTitle+": "+result.workspace
              String.concat "   " (states |> List.map(fun (_,count,caption) -> sprintf "%s %d" (tr caption) count))]
             @ section NotFound result.missing @ section Failed result.failed)

type WorkspaceView() as this =
    let Cell = CellScope()
    /// Models whose rows are expanded, kept across rebuilds.
    let expanded = HashSet<obj>(HashIdentity.Reference)
    let folderKeys = Runtime.CompilerServices.ConditionalWeakTable<Dynamic,obj>()
    /// Rows are built with the page; a workspace saved before then has none to update.
    let mutable loaded = false

    member this.wm = Cell.cacheProp this <| fun() ->
        let wm = WorkspaceModel()
        wm.init()
        // Only a workspace saved from here opens up; loaded ones start collapsed, none selected.
        wm.workspaceAdded.Add this.onWorkspaceAdded
        wm

    /// The match method's column, in logical pixels: wide enough that every method but the regular
    /// expression, the longest, stays in full view under the row's edit and delete; that one may
    /// fade under them, and shows in full on the other rows.
    member this.methodWidth : int =
        let font = SettingsUi.bodyFont()
        let logical (text:string) =
            int(Math.Ceiling(float(TextRenderer.MeasureText(text,font,Size.Empty,TextFormatFlags.NoPadding).Width)*96.0/float(Dpi.value())))
        let others = [WorkspaceWindowTitleMatchType.ExactMatch;WorkspaceWindowTitleMatchType.StartsWith
                      WorkspaceWindowTitleMatchType.EndsWith;WorkspaceWindowTitleMatchType.Contains]
                     |> List.map(MatchTypeText.label >> logical) |> List.max
        let longest = logical (MatchTypeText.label WorkspaceWindowTitleMatchType.RegEx)
        4+max (others+SettingsTreeList.OverlayReach 2) (longest+4)

    member this.list : SettingsTreeList = Cell.cacheProp this <| fun() ->
        let list =
            // The title next to the name, taking the room left, as the edit dialog has it first;
            // the match method, short and mostly the same, after it.
            new SettingsTreeList([TreeListColumn(tr Strings.Common.name,240,TextColumn)
                                  TreeListColumn(tr Strings.Common.title,0,TextColumn)
                                  TreeListColumn(tr Strings.Workspaces.matchMethod,this.methodWidth,TextColumn)
                                  // Edit and delete for the row under the pointer, over its right end:
                                  // shown on that row alone, they need no room of their own.
                                  TreeListColumn("",60,ActionColumn,Overlay=true)])
        // Columns close together: the title and the method each have room enough of their own.
        list.CellGap <- 8
        list.SelectionChanged.Add(fun _ ->
            this.wm.selected <- (match list.SelectedItem with null -> null | row -> match row.Tag with :? Dynamic as model -> box model | _ -> null))
        // Double-click (or Enter) edits the item, as its edit button does; the arrow expands.
        list.ExpandOnDoubleClick <- false
        list.ItemActivated.Add(fun _ -> this.editSelected())
        list.ExpandedChanged.Add(fun row ->
            // Opening a workspace opens its groups too, so its windows show at once.
            if row.Expanded && (row.Tag :? Workspace) then
                for group in row.Children do group.Expanded <- group.Children.Count>0
            for model in Seq.append [row] row.Children do
                if model.Expanded then expanded.Add(model.Tag) |> ignore else expanded.Remove(model.Tag) |> ignore)
        list.GlyphTips <- Map.ofList [SaveTemplateGlyph,tr Strings.GroupTemplates.saveAsTemplate
                                      LaunchGroupGlyph,tr Strings.GroupTemplates.launchNewGroup]
        list.ActionInvoked.Add(fun (row,index) ->
            let actions = defaultArg row.Actions list.RowActions
            match actions.[index],row.Tag with
            | SaveTemplateGlyph,(:? WorkspaceGroup as group) -> WorkspaceGroupLaunch.save group
            | LaunchGroupGlyph,(:? WorkspaceGroup as group) -> WorkspaceGroupLaunch.launch group
            | EditGlyph,_ -> this.editSelected()
            | DeleteGlyph,_ -> this.removeSelected()
            | _ -> ())
        // The keyboard's way to the delete button.
        list.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Delete then
                e.Handled <- true
                this.removeSelected())
        list

    member this.templateList : SettingsTreeList = Cell.cacheProp this <| fun() ->
        let list =
            new SettingsTreeList([TreeListColumn(tr Strings.Common.name,166,TextColumn)
                                  TreeListColumn(tr Strings.GroupTemplates.items,0,TextColumn)
                                  TreeListColumn("",60,ActionColumn)],
                                 ShowHeader=false,ShowExpanders=false,ExpandOnDoubleClick=false,IconSize=20,IconsAfterName=true,
                                 AccessibleName=tr Strings.GroupTemplates.title)
        list.CellGap <- 8
        list.RowActions <- [EditGlyph;DeleteGlyph]
        list.ActionIconSize <- Some 14
        let selected action =
            if not (isNull list.SelectedItem) then action (list.SelectedItem.Tag :?> string)
        let edit() = selected (fun id -> Services.program.editGroupTemplate id)
        list.ItemActivated.Add(fun _ -> edit())
        list.ActionInvoked.Add(fun (_,action) -> if action=0 then edit() else selected GroupTemplates.delete)
        list.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Delete then
                e.Handled <- true
                selected GroupTemplates.delete)
        list

    member private this.templateCard : SettingsListCard = Cell.cacheProp this <| fun() ->
        new SettingsListCard(this.templateList,Margin=Padding(0,Dpi.scale 8,0,0))

    member private this.reloadTemplates(select:string option) =
        let list = this.templateList
        let selected = defaultArg select (if isNull list.SelectedItem then null else list.SelectedItem.Tag :?> string)
        ImgHelper.disposeItems list.Roots
        list.Roots.Clear()
        for template in GroupTemplates.list() do
            let names,targets = GroupTemplates.summary template
            let row = TreeListItem(template.name,Tag=template.id,Values=[|"";names|])
            ApplicationNames.setTemplateIcons row (Dpi.scale list.IconSize) targets
            list.Roots.Add row
        this.templateCard.Height <- this.templateCard.Padding.Vertical + Dpi.scale list.RowHeight * (max 1 (min 4 list.Roots.Count))
        list.Rebuild()
        list.SelectedItem <- list.Roots |> Seq.tryFind(fun row -> row.Tag=box selected) |> Option.toObj

    member this.openTemplateButton : Button = Cell.cacheProp this <| fun() ->
        let btn = SettingsUi.button (tr Strings.GroupTemplates.launchNewGroup)
        let list = this.templateList
        btn.Kind <- SettingsButtonKind.Primary
        btn.Enabled <- false
        list.SelectionChanged.Add(fun _ -> btn.Enabled <- not (isNull list.SelectedItem))
        btn.Click.Add(fun _ ->
            if not (isNull list.SelectedItem) then Services.program.openGroupTemplate (list.SelectedItem.Tag :?> string))
        btn

    /// Settings has focus, so let the user choose which live group to capture.
    member this.saveTemplateButton : Button = Cell.cacheProp this <| fun() ->
        let btn = SettingsUi.button (tr Strings.GroupTemplates.saveFromGroup)
        btn.Click.Add(fun _ -> Services.program.saveGroupTemplate IntPtr.Zero)
        btn

    member this.panel : SettingsListPage = Cell.cacheProp this <| fun() ->
        let panel =
            // No title: the sidebar already names the page, and its sections start it.
            new SettingsListPage("",
                                 "",
                                 this.list,
                                 [],
                                 extra=this.parts,minimumListHeight=140)
        // In the order ActionInvoked expects them.
        if not this.wm.isReadOnly then this.list.RowActions <- [EditGlyph;DeleteGlyph]
        loaded <- true
        this.reload()
        // A workspace saved by shortcut meanwhile shows here, and is not lost at this page's next save.
        let saved = WorkspaceModel.saved.Subscribe(fun source ->
            if not (obj.ReferenceEquals(source,this.wm)) then
                this.wm.loadSettings()
                this.reload())
        this.reloadTemplates None
        let templates = GroupTemplates.changed.Subscribe(this.reloadTemplates)
        let restore = WorkspaceModel.restoreChanged.Subscribe(fun () -> this.restoreButton.Enabled <- this.wm.canRestore)
        panel.Disposed.Add(fun _ ->
            restore.Dispose()
            saved.Dispose()
            templates.Dispose()
            ImgHelper.disposeItems this.templateList.Roots
            ImgHelper.disposeItems this.list.Roots)
        panel

    /// Rebuilds the rows from the model in the order saved, keeping expansion and selection.
    member this.reload(?select:obj) =
        let list = this.list
        let selected = defaultArg select (if isNull list.SelectedItem then null else list.SelectedItem.Tag)
        let rec item (model:Dynamic) : TreeListItem =
            let showSettings : bool = model?showSettings
            let glyph =
                match box model with
                | :? Workspace -> WorkspaceGlyph
                | :? WorkspaceGroup -> GroupGlyph
                | _ -> WindowGlyph
            let row = TreeListItem(model?name,Glyph=glyph,Tag=model,Expanded=expanded.Contains(model))
            match box model with
            | :? WorkspaceGroup as group when not group.independent && not group.windows.isEmpty && not this.wm.isReadOnly ->
                row.Actions <- Some [SaveTemplateGlyph;LaunchGroupGlyph;EditGlyph;DeleteGlyph]
            | :? WorkspaceWindow as window -> row.Icon <- Option.toObj (ApplicationNames.appIcon window.processPath None)
            | _ -> ()
            if showSettings then row.Values <- [|"";model?title;MatchTypeText.label (model?matchType)|]
            let independent = lazy (
                let key = folderKeys.GetOrCreateValue(model)
                TreeListItem(tr Strings.Workspaces.independentWindows,Glyph=WorkspaceGlyph,Tag=key,Actions=Some [],Expanded=expanded.Contains key))
            for child in (model?children : List2<Dynamic>).list do
                match box child with
                | :? WorkspaceGroup as group when group.independent ->
                    for window in group.windows.list do independent.Value.Add(item window) |> ignore
                | _ -> row.Add(item child) |> ignore
            if independent.IsValueCreated then row.Add(independent.Value) |> ignore
            row
        ImgHelper.disposeItems list.Roots
        list.Roots.Clear()
        list.Roots.AddRange(this.wm.workspaces.list |> List.map(fun ws -> item ws))
        list.Rebuild()
        let rec find (items:IReadOnlyList<TreeListItem>) =
            items |> Seq.tryPick(fun row -> if Object.ReferenceEquals(row.Tag,selected) then Some row else find row.Children)
        list.SelectedItem <- (if isNull selected then null else find list.Roots |> Option.toObj)

    member this.newButton : Button = Cell.cacheProp this <| fun() ->
        let btn = SettingsUi.button (tr Strings.Workspaces.saveCurrent)
        btn.Enabled <- not this.wm.isReadOnly
        btn.Click.Add <| fun _ -> this.wm.create()
        btn

    /// The group editor over the desktop as it is now: what to arrange before saving a workspace.
    member this.editGroupsButton : Button = Cell.cacheProp this <| fun() ->
        let btn = SettingsUi.button (tr Strings.Settings.editGroups.caption)
        btn.Name <- "edit-groups"
        btn.Click.Add <| fun _ -> Services.program.editGroups IntPtr.Zero
        btn

    /// The page's first part, over the saved workspaces and their buttons: the groups as they
    /// are, with the editor's button, then the saved part's own heading.
    /// The saved part's note at the right of its heading.
    member this.savedNote : Label = Cell.cacheProp this <| fun() ->
        new Label(Text=tr Strings.Workspaces.savedDescription,AutoSize=true,Tag="muted",UseMnemonic=false)
    member this.nowNote : Label = Cell.cacheProp this <| fun() ->
        new Label(Text=tr Strings.Workspaces.groupsNowDescription,AutoSize=true,Tag="muted",UseMnemonic=false)

    /// How saving and restoring work, beside the saved part's heading, which it is about.
    member this.helpButton : SettingsHelpButton = Cell.cacheProp this <| fun() ->
        new SettingsHelpButton(tr Strings.Workspaces.help,AccessibleName=tr Strings.SettingsWindow.howToUse,Font=SettingsUi.bodyFont())

    /// The flexible middle column keeps each section's description and switch at the right edge.
    member this.parts : Control = Cell.cacheProp this <| fun() ->
        let block = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Margin=Padding.Empty)
        block.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        let line (left:Control list) (right:Control list) =
            let row = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=left.Length+1+right.Length,
                                           RowCount=1,Margin=Padding.Empty)
            left |> List.iteri(fun i control ->
                row.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
                control.Anchor <- AnchorStyles.Left
                control.Margin <- Padding(0,0,Dpi.scale 8,0)
                row.Controls.Add(control,i,0))
            row.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
            right |> List.iteri(fun i control ->
                row.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
                control.Anchor <- AnchorStyles.Right
                control.Margin <- Padding(Dpi.scale 8,0,0,0)
                row.Controls.Add(control,left.Length+1+i,0))
            row
        let heading text top beside (note:Label) =
            let title = new Label(Text=text,AutoSize=true,Font=SettingsUi.subsectionFont(),UseMnemonic=false)
            let row = line ((title :> Control)::beside) []
            note.Anchor <- AnchorStyles.Left ||| AnchorStyles.Right
            note.TextAlign <- ContentAlignment.MiddleRight
            note.Margin <- Padding.Empty
            row.Controls.Add(note,row.ColumnCount-1,0)
            row.Margin <- Padding(0,Dpi.scale top,0,Dpi.scale 8)
            row
        let toggle = SettingsBindings.settingToggle "workspaceLaunchMissing"
        toggle.AccessibleName <- tr Strings.Workspaces.launchMissing
        let caption = new Label(Text=toggle.AccessibleName,AutoSize=true,UseMnemonic=false,Cursor=Cursors.Hand)
        caption.Click.Add(fun _ -> toggle.Checked <- not toggle.Checked)
        // Keep the switch with its caption when a translation is too wide for the button row.
        let actions = line [this.newButton;this.restoreButton] []
        let launch = line [] [caption;toggle]
        launch.Anchor <- AnchorStyles.Right
        actions.RowCount <- 2
        actions.Controls.Add(launch,2,0)
        let fitLaunch() =
            let needed (control:Control) = control.GetPreferredSize(Size.Empty).Width+control.Margin.Horizontal
            let below = needed this.newButton + needed this.restoreButton + needed launch > block.ClientSize.Width
            if below<>(actions.GetRow(launch)=1) then
                actions.SuspendLayout()
                actions.SetCellPosition(launch,if below then TableLayoutPanelCellPosition(0,1) else TableLayoutPanelCellPosition(2,0))
                actions.SetColumnSpan(launch,if below then 3 else 1)
                launch.Margin <- Padding(0,(if below then Dpi.scale 8 else 0),0,0)
                actions.ResumeLayout()
        block.SizeChanged.Add(fun _ -> fitLaunch())
        caption.FontChanged.Add(fun _ -> fitLaunch())
        let templateNote = new Label(Text=tr Strings.GroupTemplates.description,AutoSize=true,Tag="muted",UseMnemonic=false)
        for control in [ heading (tr Strings.Workspaces.groupsNow) 0 [] this.nowNote :> Control
                         line [this.editGroupsButton] []
                         heading (tr Strings.GroupTemplates.title) 24 [] templateNote
                         line [this.saveTemplateButton;this.openTemplateButton] []
                         this.templateCard :> Control
                         heading (tr Strings.Workspaces.savedWorkspaces) 24 [this.helpButton] this.savedNote
                         actions ] do
            SettingsUi.add block control
        // The list stands a little under the saved part's buttons.
        block.Padding <- Padding(0,0,0,Dpi.scale 8)
        block :> Control

    member this.restoreButton : Button = Cell.cacheProp this <| fun() ->
        let btn = SettingsUi.button (tr Strings.Workspaces.restoreSelected)
        // The accent marks restoring the selected workspace or group, apart from saving a new one.
        btn.Kind <- SettingsButtonKind.Primary
        btn.Enabled <- false
        btn.Click.Add <| fun _ ->
            WorkspaceModel.beginRestore(fun finish ->
                match this.wm.restore() with
                | None -> finish()
                | Some result ->
                    // Closing the report does not stop a launch already under way.
                    let mutable started = false
                    let launch first shown =
                        started <- true
                        this.wm.launchMissing(first,fun next ->
                            try shown next
                            finally finish())
                    result.confirm(fun confirmed ->
                        try
                            if not btn.IsDisposed then
                                use dialog = new WorkspaceRestoreDialog(this.wm.manualResult confirmed,launch,autoLaunch=this.wm.autoLaunchMissing)
                                dialog.ShowDialog(btn.FindForm()) |> ignore
                        finally
                            if not started then finish()))
        // Once the turn's changes are done: deleting a row selects it first, then nothing, and
        // following each step lit the button for a moment at every delete.
        let mutable pending = false
        let settle () =
            pending <- false
            if not btn.IsDisposed then btn.Enabled <- this.wm.canRestore
        this.wm.canRestoreChanged.Add <| fun _ ->
            if not btn.IsHandleCreated then settle()
            elif not pending then
                pending <- true
                btn.BeginInvoke(Action settle) |> ignore
        btn

    member private this.editSelected() =
        if not this.wm.isReadOnly && not (isNull this.wm.selected) then
            match this.wm.beginEdit() with
            | Some editInfo -> if this.showEditDialog editInfo then this.reload()
            | None -> ()

    member private this.removeSelected() =
        if not this.wm.isReadOnly && not (isNull this.wm.selected) then
            this.wm.remove()
            this.reload()

    /// Long translated labels should fit on one line without shrinking the editor.
    static member editLabelWidth (fields:EditField list) =
        let width (TextField(caption,_) | ChoiceField(caption,_,_)) =
            TextRenderer.MeasureText(caption,SettingsUi.bodyFont(),Size.Empty,TextFormatFlags.NoPrefix).Width+Dpi.scale 8
        fields |> List.map width |> List.fold max (Dpi.scale 112)

    member private this.showEditDialog(editInfo:IEditInfo) =
        let fields = editInfo.fields
        let labelWidth = WorkspaceView.editLabelWidth fields
        use form = new Form(Font=SettingsUi.bodyFont(),FormBorderStyle=FormBorderStyle.FixedDialog,
                            MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,
                            StartPosition=FormStartPosition.CenterParent)
        form.ClientSize <- Size(labelWidth+Dpi.scale 328,Dpi.scale (96+fields.Length*48))
        let table = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=2,
                                          RowCount=fields.Length+1,Padding=Padding(Dpi.scale 20))
        table.ColumnStyles.Add(ColumnStyle(SizeType.Absolute,float32 labelWidth)) |> ignore
        table.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.0f)) |> ignore
        fields |> List.iteri (fun i field ->
            table.RowStyles.Add(RowStyle(SizeType.Absolute,float32(Dpi.scale 48))) |> ignore
            let caption,input =
                match field with
                | TextField(caption,editor) ->
                    let control = editor.control
                    control.AccessibleName <- caption
                    caption,new SettingsTextInput(control) :> Control
                | ChoiceField(caption,choices,selected) ->
                    let choice = SettingsUi.choice choices
                    choice.AccessibleName <- caption
                    choice.SelectedIndex <- selected.Value
                    choice.SelectedIndexChanged.Add(fun _ -> selected.Value <- choice.SelectedIndex)
                    caption,choice :> Control
            let label = new Label(Text=caption,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,
                                  UseMnemonic=false,Margin=Padding.Empty)
            input.Dock <- DockStyle.Fill
            input.Margin <- Padding(0,Dpi.scale 6,0,Dpi.scale 6)
            table.Controls.Add(label,0,i)
            table.Controls.Add(input,1,i))
        table.RowStyles.Add(RowStyle(SizeType.Percent,100.0f)) |> ignore
        let buttons = new FlowLayoutPanel(Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,
                                           WrapContents=false,Margin=Padding.Empty)
        let okButton = SettingsUi.button (tr Strings.Common.save)
        okButton.Kind <- SettingsButtonKind.Primary
        let cancelButton = SettingsUi.button (tr Strings.Common.cancel)
        okButton.Click.Add(fun _ ->
            try
                this.wm.commitEdit editInfo
                form.DialogResult <- DialogResult.OK
            with ex -> Alert.show AlertKind.Warning (tr Strings.Workspaces.invalidSetting) ex.Message)
        cancelButton.DialogResult <- DialogResult.Cancel
        buttons.Controls.Add(okButton)
        buttons.Controls.Add(cancelButton)
        table.Controls.Add(buttons,0,fields.Length)
        table.SetColumnSpan(buttons,2)
        form.Controls.Add(table)
        form.AcceptButton <- okButton
        form.CancelButton <- cancelButton
        form.ShowIcon <- false
        ThemeBinding.watch form (fun () -> SettingsUi.apply form)
        form.Text <- tr (Strings.Workspaces.editTitle editInfo.title)
        form.ShowDialog(this.panel) = DialogResult.OK

    /// A newly saved workspace opens fully expanded and selected; the others collapse.
    member this.onWorkspaceAdded(ws:Workspace) =
        expanded.Clear()
        let rec expand (model:Dynamic) =
            expanded.Add(model) |> ignore
            (model?children : List2<Dynamic>).iter expand
        expand ws
        expanded.Add(folderKeys.GetOrCreateValue(ws)) |> ignore
        if loaded then this.reload(box ws)

    interface ISettingsView with
        member x.key = SettingsViewType.LayoutSettings
        member x.title = tr Strings.Pages.workspaces
        member x.control = this.panel :> Control
