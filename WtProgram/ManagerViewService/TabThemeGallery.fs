namespace Bemo

open System
open System.Drawing
open System.Windows.Forms
open System.Runtime.InteropServices

module internal ThemeGallery =
    type Section = Family of ThemeCategory | Materials | Gradients

    // Group built-ins by appearance. Saved copies always stay in My themes.
    let section (theme:TabThemeDefinition) =
        // Editing a fill must not move a built-in to a different group.
        let theme = TabThemeBuiltins.tryFind theme.id |> Option.defaultValue theme
        match theme.category with
        | UserTheme when theme.id=ThemePresets.customKey -> Family ClassicTheme
        | StyledTheme ->
            match Option.orElse theme.dark theme.light |> Option.map(fun variant -> variant.fill) with
            | Some (MaterialSpec (Blueprint | Filmstrip | Sketch | Decorative _)) -> Family StyledTheme
            | Some (GlassSpec _ | MaterialSpec _ | ImageSpec _) -> Materials
            | Some (GradientSpec _) -> if theme.id="celadon-gradient" then Materials else Gradients
            | Some SolidSpec | None -> Family StyledTheme
        | category -> Family category

    let private sections() =
        [ Family UserTheme,tr Strings.Themes.personal
          Materials,tr Strings.Themes.materials
          Gradients,tr Strings.Themes.gradients
          Family StyledTheme,tr Strings.Themes.styled
          Family VividTheme,tr Strings.Themes.vivid
          Family ClassicTheme,tr Strings.Themes.classic
          Family EditorTheme,tr Strings.Themes.editors ]

    /// Retain catalogue indices so a grouped picker can apply the same choices.
    let groups entries =
        let indexed = List.indexed entries
        [ for key,label in sections() do
              let items = indexed |> List.filter(fun (_,theme) -> section theme=key)
              if not items.IsEmpty then yield key,label,items ]

    let matches query (theme:TabThemeDefinition) =
        if String.IsNullOrWhiteSpace query then true
        else
            let names = (defaultArg theme.author "") :: ThemeRegistry.searchNames theme
            let text = names |> String.concat " " |> SearchText.key
            (SearchText.key query).Split([|' '|],StringSplitOptions.RemoveEmptyEntries) |> Array.forall text.Contains

    let builtin (theme:TabThemeDefinition) = (TabThemeBuiltins.tryFind theme.id).IsSome
    let editLabel (theme:TabThemeDefinition) =
        if builtin theme || (theme.category=UserTheme && theme.id<>ThemePresets.customKey) then Strings.Common.edit
        else Strings.Themes.editCopy
    let canRestore prefs theme =
        builtin theme && ([false;true] |> List.exists(fun side -> PaletteEditing.isEdited side prefs theme.id))

    let label action =
        let _,text,_ = TabThemeActions.entries |> List.find(fun (_,_,item) -> item=action)
        tr text

    let rowLabel theme = function
        | EditTheme -> tr (editLabel theme)
        | action -> label action

    let duplicateGlyph (g:Graphics) (rect:Rectangle) color =
        if not (UiFace.glyph g 0xE8C8 (RectangleF.op_Implicit rect) color) then
            let a = float32 rect.Width/16.f
            let x,y = float32 rect.X,float32 rect.Y
            use pen = new Pen(color,max 1.f a)
            g.DrawLines(pen,[| PointF(x+4.f*a,y+11.f*a); PointF(x+a,y+11.f*a)
                               PointF(x+a,y+a); PointF(x+11.f*a,y+a); PointF(x+11.f*a,y+4.f*a) |])
            g.DrawRectangle(pen,x+5.f*a,y+5.f*a,10.f*a,10.f*a)

    let hint (button:Button) =
        let tip = SettingsPartHover(button)
        button.MouseHover.Add(fun _ -> tip.Show(button.AccessibleName,button.ClientRectangle))
        button.MouseDown.Add(fun _ -> tip.Hide())
        button.Click.Add(fun _ -> tip.Hide())
        button.EnabledChanged.Add(fun _ -> tip.Hide())
        button.TextChanged.Add(fun _ -> tip.Hide())

    let action name caption icon =
        let label = tr caption
        let button = new SettingsIconButton(icon,label,Name=name,Text=label,showTip=false,Cursor=Cursors.Hand)
        hint button
        button

    let glyph kind = CustomIcon(fun g box color -> SettingsTreeList.drawGlyph(g,kind,box,color))

    let chevrons expand =
        CustomIcon(fun g box color ->
            let unit = float32 box.Width/16.0f
            let at x y = PointF(float32 box.X+x*unit,float32 box.Y+y*unit)
            use pen = new Pen(color,1.35f*unit,StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round,
                              LineJoin=Drawing2D.LineJoin.Round)
            let tip,wing = if expand then 1.5f,5.5f else 6.0f,2.0f
            for peak,ends in [tip,wing;16.f-tip,16.f-wing] do
                g.DrawLines(pen,[|at 3.5f ends;at 8.f peak;at 12.5f ends|]))

    let ellipsis (g:Graphics) (box:Rectangle) color =
        use brush = new SolidBrush(color)
        let unit = float32 box.Width/16.f
        for x in [3.f;8.f;13.f] do
            g.FillEllipse(brush,float32 box.X+(x-1.25f)*unit,float32 box.Y+6.75f*unit,2.5f*unit,2.5f*unit)

type private ThemePreviewImage = { bitmap: Bitmap; mutable used: int64 }

type private ThemeRow = {
    section: ThemeGallery.Section
    title: string
    theme: TabThemeDefinition option
    secondary: TabThemeAction option
    top: int }
    with
        member row.Key = row.section,(row.theme |> Option.map(fun theme -> theme.id))

/// The cursor can visit headings and search results without changing the applied theme.
type private ThemeTable(settings:ISettings,create:SettingsIconButton,more:SettingsCombo,searchBox:SettingsSearchBox) as this =
    inherit Control()
    let bar = new SettingsScrollBar(TabStop=false)
    let library = new Panel(Name="theme-library-actions",Tag="surface")
    let expandAll = ThemeGallery.action "theme-expand-all" Strings.Themes.expandAll (ThemeGallery.chevrons true)
    let collapseAll = ThemeGallery.action "theme-collapse-all" Strings.Themes.collapseAll (ThemeGallery.chevrons false)
    let images = Collections.Generic.Dictionary<struct(string*bool),ThemePreviewImage>()
    let titleHeights = Collections.Generic.Dictionary<string,int>()
    let mutable useOrder = 0L
    let changed = Event<unit>()
    let picked = Event<TabThemeDefinition>()
    let actionRequested = Event<TabThemeAction * TabThemeDefinition * bool>()
    let actionHint = SettingsPartHover(this)
    let rowMenu = ThemeUi.choice "theme-row-menu" (tr Strings.Themes.more) [|tr Strings.Themes.more|]
    let mutable menuTarget = None
    let mutable catalog : ThemeRow[] = [||]
    let mutable rows : ThemeRow[] = [||]
    let mutable headings : int[] = [||]
    let mutable folded : Set<ThemeGallery.Section> = Set.empty
    let mutable profile = false
    let mutable indicator = settings.getValue "activeTabIndicator" :?> string
    let mutable applied = "",false
    let mutable cursor = -1
    let mutable offset = 0
    let mutable total = 0
    let mutable hot = None
    let mutable overAction = None
    let mutable pressedAction = None
    let mutable wheelPoint : Point option = None
    let header() = Dpi.scale 37
    let layoutActions() =
        let d = Dpi.scale
        let side = d 30
        let y = (header()-side)/2
        collapseAll.SetBounds(this.Width-d 8-side,y,side,side)
        expandAll.SetBounds(collapseAll.Left-d 4-side,y,side,side)
        library.SetBounds(expandAll.Left-d 80,y,d 34+side,side)
        let searchWidth = max (d 138) (min (d 240) (this.Width*28/100))
        searchBox.SetBounds(library.Left-d 10-searchWidth,y,searchWidth,side)
        create.SetBounds(0,0,side,side)
        more.SetBounds(d 34,0,side,side)
    let rowHeight() = Dpi.scale 47
    let heading() = Dpi.scale 32
    let height (row:ThemeRow) = if row.theme.IsSome then rowHeight() else heading()
    let viewport() = max 1 (this.Height-header())
    let width() = if total>viewport() then this.Width-bar.Width else this.Width
    let titleWidth() =
        min (Dpi.scale 215) (width()*28/100)
    // Leave the last slot empty when a row cannot be removed or restored.
    let actionBounds y action =
        let d = Dpi.scale
        let side = d 28
        let offset = match action with EditTheme -> d 64 | DuplicateTheme -> d 32 | _ -> 0
        Rectangle(width()-d 6-side-offset,y+(rowHeight()-side)/2,side,side)
    let actionsLeft() = (actionBounds 0 EditTheme).Left
    let canActivate index x = rows.[index].theme.IsNone || x<actionsLeft()
    let sampleBounds top height =
        let left = titleWidth()
        Rectangle(left,top,max 1 (actionsLeft()-left),height)
    let release() =
        for image in images.Values do image.bitmap.Dispose()
        images.Clear()
        titleHeights.Clear()
    let maximum() = max 0 (total-viewport())
    let clamp value = max 0 (min value (maximum()))
    let headingColor (p:SettingsPalette) =
        if SystemInformation.HighContrast then p.background else Theme.blend 0.2 p.border p.background
    let clearHover() =
        hot <- None
        overAction <- None
        actionHint.Hide()
        if this.Cursor<>Cursors.Default then this.Cursor <- Cursors.Default
    let applyOffset value =
        offset <- value
        bar.configure(maximum(),viewport(),offset)
        clearHover()
        pressedAction <- None
        this.Invalidate()
    let smooth = new SmoothScroller((fun () -> offset),clamp,applyOffset)
    let mutable remainder = 0
    let stop() =
        smooth.stop()
        wheelPoint <- None
        remainder <- 0
    let scroll value =
        wheelPoint <- None
        remainder <- 0
        smooth.jump value
    let wheel point (e:MouseEventArgs) =
        let lines = SystemInformation.MouseWheelScrollLines
        let notch = if lines<0 then max 1 (viewport()-heading()) else Dpi.scale 18*lines
        // A high-resolution wheel can deliver less than one pixel per message.
        let distance = remainder-e.Delta*notch
        remainder <- distance%120
        let delta = distance/120
        if delta<>0 && (smooth.scrolling || clamp (offset+delta)<>offset) then
            wheelPoint <- point
            smooth.by delta
        match e with :? HandledMouseEventArgs as handled -> handled.Handled <- true | _ -> ()

    let arrange() =
        let oldWidth = width()
        total <- 0
        rows <- catalog |> Array.choose(fun row ->
            if row.theme.IsSome && folded.Contains row.section then None
            else
                let top = total
                total <- total+height row
                Some {row with top=top})
        headings <- rows |> Array.indexed |> Array.choose(fun (i,row) -> if row.theme.IsNone then Some i else None)
        // Folding the last long section can free up the scrollbar's width.
        if width()<>oldWidth then release()
        // A partially folded list supports both actions in a single click.
        expandAll.Enabled <- headings |> Array.exists(fun i -> folded.Contains rows.[i].section)
        collapseAll.Enabled <- headings |> Array.exists(fun i -> not (folded.Contains rows.[i].section))

    // The checked row shows the actual variant, including a manual override.
    let displaySide (theme:TabThemeDefinition) =
        if theme.id=fst applied then snd applied else ThemeRegistry.availableSide profile theme
    let focus index =
        cursor <- index
        let description,name =
            if index<0 then "",tr Strings.Themes.noneFound
            else
                let row = rows.[index]
                match row.theme with
                | Some theme -> "",row.title+" · "+ThemeUi.side (displaySide theme)
                | None ->
                    let action = if folded.Contains row.section then Strings.GroupEditor.expandRow else Strings.GroupEditor.collapseRow
                    tr action,row.title
        this.AccessibleName <- name
        this.AccessibleDescription <- description
        this.Invalidate()
        changed.Trigger()

    let reveal index =
        let row = rows.[index]
        let above = if row.theme.IsSome then heading() else 0
        if row.top-above<offset then scroll (row.top-above)
        elif row.top+height row>offset+viewport() then scroll (row.top+height row-viewport())
    let move index =
        stop()
        if rows.Length>0 then
            let target = max 0 (min (rows.Length-1) index)
            reveal target
            focus target
    // After wheel scrolling the cursor may be far outside the current page.
    let navigate delta =
        let visible row =
            let above = if row.theme.IsSome then heading() else 0
            row.top>=offset+above && row.top+height row<=offset+viewport()
        if cursor>=0 && visible rows.[cursor] then move (cursor+delta)
        else
            let edge = if delta>0 then Array.tryFindIndex else Array.tryFindIndexBack
            let first = rows |> edge (fun row -> row.theme.IsSome && visible row)
            move (match first with Some i -> i+delta-sign delta | None -> 0)

    let headerIndex section = headings |> Array.find(fun i -> rows.[i].section=section)
    let toggle section =
        let previous = rows.[headerIndex section].top
        folded <- if folded.Contains section then folded.Remove section else folded.Add section
        arrange()
        // A pinned heading stays at the top and a lower heading stays under the pointer.
        scroll (min offset previous)
        focus (headerIndex section)
    let foldAll collapse =
        folded <- if collapse then headings |> Seq.map(fun i -> rows.[i].section) |> Set.ofSeq else Set.empty
        arrange()
        scroll 0
        focus 0
        this.Focus() |> ignore
    let activate index =
        if index>=0 then
            let row = rows.[index]
            match row.theme with
            | None -> toggle row.section
            | Some theme ->
                move index
                picked.Trigger(theme)

    // The next group pushes the pinned heading away. Hit testing uses the same bounds.
    let headingY n =
        let top = rows.[headings.[n]].top
        let bottom = if n+1<headings.Length then rows.[headings.[n+1]].top else total
        header()+max top (min offset (bottom-heading()))-offset

    let hit (pt:Point) =
        if pt.X<0 || pt.X>=width() || pt.Y<header() || pt.Y>=this.Height then None
        else
            let mutable headingHit = None
            for n in 0..headings.Length-1 do
                let y = headingY n
                if pt.Y>=y && pt.Y<y+heading() then headingHit <- Some headings.[n]
            match headingHit with
            | Some _ -> headingHit
            | None ->
                let y = pt.Y-header()+offset
                rows |> Array.tryFindIndex(fun row -> row.theme.IsSome && row.top<=y && y<row.top+rowHeight())

    let actionAt index (pt:Point) =
        let row = rows.[index]
        let bounds = actionBounds (header()+row.top-offset)
        if row.theme.IsNone then None
        elif (bounds EditTheme).Contains pt then Some EditTheme
        elif (bounds DuplicateTheme).Contains pt then Some DuplicateTheme
        elif (bounds DeleteTheme).Contains pt then row.secondary
        else None

    let updateHover (pt:Point) showHint =
        let next = hit pt
        let action = next |> Option.bind(fun i -> actionAt i pt)
        let clickable = action.IsSome || (next |> Option.exists(fun i -> canActivate i pt.X))
        let pointer = if clickable then Cursors.Hand else Cursors.Default
        if this.Cursor<>pointer then this.Cursor <- pointer
        if next<>hot || overAction<>action then
            hot <- next
            overAction <- action
            // MouseHover fires once for the whole table. Retarget the hint within a row too.
            match next,action with
            | Some i,Some command when showHint ->
                let row = rows.[i]
                let label = ThemeGallery.rowLabel row.theme.Value command
                actionHint.Show(label,actionBounds (header()+row.top-offset) command)
            | _ -> actionHint.Hide()
            this.Invalidate()

    let showRowMenu index point =
        let row = rows.[index]
        row.theme |> Option.iter(fun theme ->
            actionHint.Hide()
            let actions = [|yield EditTheme; yield DuplicateTheme; yield CopyTheme; yield ExportTheme
                            yield! Option.toList row.secondary|]
            menuTarget <- Some(theme,displaySide theme,actions)
            rowMenu.AccessibleName <- row.title
            rowMenu.ReplaceItems(Array.append [|tr Strings.Themes.more|] (Array.map (ThemeGallery.rowLabel theme) actions))
            rowMenu.SelectedIndex <- 0
            rowMenu.SeparatorsBefore <- if row.secondary.IsSome then [3;5] else [3]
            rowMenu.DropDownAnchor <- Some(Rectangle(this.PointToScreen(point),Size(1,1)))
            rowMenu.OpenDropDown())

    let drawSample (g:Graphics) (theme:TabThemeDefinition) side (cell:Rectangle) =
        useOrder <- useOrder+1L
        let key = struct(theme.id,side)
        match images.TryGetValue key with
        | true,image ->
            image.used <- useOrder
            TabThemePreview.draw g cell image.bitmap
        | _ ->
            ThemeDraft.variant side theme |> Option.iter(fun variant ->
                let width = max 1 (min (Dpi.scale 780) (cell.Width-Dpi.scale 18))
                let resolved = ThemeRegistry.resolveTheme side (theme,variant)
                let image = TabThemePreview.render side JoinedTabs indicator TabThemePreview.States width resolved
                // Keep the built-ins warm. A large personal collection evicts one cold preview at a time.
                if images.Count>=max 64 (viewport()/rowHeight()*3) then
                    let oldest = images |> Seq.minBy(fun entry -> entry.Value.used)
                    images.Remove(oldest.Key) |> ignore
                    oldest.Value.bitmap.Dispose()
                images.[key] <- {bitmap=image; used=useOrder}
                TabThemePreview.draw g cell image)

    let drawHeading (g:Graphics) (p:SettingsPalette) n =
        let index = headings.[n]
        let row = rows.[index]
        let y = headingY n
        if y+heading()>header() && y<this.Height then
            let opened = not (folded.Contains row.section)
            let hover = hot=Some index
            let contrast = SystemInformation.HighContrast
            let fill = headingColor p
            let ink = if hover then p.text else p.muted
            let rect = Rectangle(0,y,width(),heading())
            ThemeUi.fill g fill rect
            ThemeUi.fill g p.border (Rectangle(0,y,rect.Width,1))
            let cx,cy = Dpi.scale 16,y+heading()/2
            let s = Dpi.scale 4
            use pen = new Pen((if hover && contrast then p.onAccent else ink),max 1.5f (float32 (Dpi.scale 1)))
            let state = g.Save()
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            if hover then
                let r = Dpi.scale 11
                use brush = new SolidBrush(if contrast then p.accent else p.selection)
                g.FillEllipse(brush,cx-r,cy-r,r*2,r*2)
            let points =
                if opened then [|Point(cx-s,cy-s/2);Point(cx,cy+s/2);Point(cx+s,cy-s/2)|]
                else [|Point(cx-s/2,cy-s);Point(cx+s/2,cy);Point(cx-s/2,cy+s)|]
            g.DrawLines(pen,points)
            g.Restore(state)
            ThemeUi.text g ink (ThemeUi.smallFont()) row.title (Rectangle(Dpi.scale 30,y,width()-Dpi.scale 42,heading())) TextFormatFlags.Left
            if cursor=index && this.Focused && this.KeyboardFocus then
                ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(rect,-2,-2),ink,fill)

    let drawRow (g:Graphics) (p:SettingsPalette) index (row:ThemeRow) (theme:TabThemeDefinition) y =
        let picked = theme.id=fst applied
        let ink = if picked && SystemInformation.HighContrast then p.onAccent else p.text
        let rect = Rectangle(0,y,width(),rowHeight())
        let fill =
            if picked then
                if SystemInformation.HighContrast then p.selection else Theme.blend 0.16 p.accent p.surface
            elif hot=Some index then p.hover
            else p.surface
        ThemeUi.fill g fill rect
        let textRect = Rectangle(Dpi.scale 30,y,titleWidth()-Dpi.scale 38,rowHeight())
        let font = if picked then SettingsUi.subsectionFont() else this.Font
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.WordBreak ||| TextFormatFlags.EndEllipsis |||
                    TextFormatFlags.TextBoxControl ||| TextFormatFlags.PreserveGraphicsClipping
        let h =
            match titleHeights.TryGetValue theme.id with
            | true,h -> h
            | _ ->
                let measured = TextRenderer.MeasureText(g,row.title,font,Size(textRect.Width,Int32.MaxValue),flags)
                let h = min (textRect.Height-Dpi.scale 6) measured.Height
                titleHeights.[theme.id] <- h
                h
        let title = Rectangle(textRect.X,textRect.Y+(textRect.Height-h)/2,textRect.Width,h)
        TextRenderer.DrawText(g,row.title,font,title,ink,flags)
        let drawAction action =
            let box = actionBounds y action
            let pointed = overAction=Some action
            let contrast = SystemInformation.HighContrast
            let state = g.Save()
            if pointed then
                g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                use path = SettingsShapes.rounded (RectangleF.op_Implicit box) (SettingsShapes.controlRadius())
                use brush = new SolidBrush(if contrast then SystemColors.Highlight else Color.FromArgb(36,p.text))
                g.FillPath(brush,path)
            let color = if contrast && pointed then SystemColors.HighlightText elif pointed || contrast then ink else p.muted
            let inset = (box.Width-Dpi.scale 15)/2
            let rect = Rectangle.Inflate(box,-inset,-inset)
            match action with
            | RestoreBuiltinTheme -> SettingsResetButton.DrawGlyph(g,RectangleF.op_Implicit rect,color)
            | EditTheme -> SettingsTreeList.drawGlyph(g,EditGlyph,rect,color)
            | DuplicateTheme -> ThemeGallery.duplicateGlyph g rect color
            | DeleteTheme -> SettingsTreeList.drawGlyph(g,DeleteGlyph,rect,color)
            | _ -> ()
            g.Restore state
        if hot=Some index then
            drawAction EditTheme
            drawAction DuplicateTheme
            row.secondary |> Option.iter drawAction
        if picked then
            let state = g.Save()
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            let d = Dpi.scale
            let x,mid,r = d 16,rect.Top+rect.Height/2,d 8
            use marker = new SolidBrush(p.accent)
            use pen = new Pen(p.onAccent,Dpi.scaleF 1.8 |> float32)
            g.FillEllipse(marker,x-r,mid-r,r*2,r*2)
            g.DrawLines(pen,[|Point(x-d 4,mid);Point(x-d 1,mid+d 3);Point(x+d 4,mid-d 3)|])
            g.Restore(state)
        drawSample g theme (displaySide theme) (sampleBounds y (rowHeight()))
        // Find keeps focus in its text box while marking the match in the list.
        if cursor=index && (not picked || (this.Focused && this.KeyboardFocus)) then
            ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(rect,-2,-2),ink,fill)

    do
        this.SetStyle(ControlStyles.Selectable ||| ControlStyles.UserPaint ||| ControlStyles.ResizeRedraw |||
                      ControlStyles.AllPaintingInWmPaint ||| ControlStyles.OptimizedDoubleBuffer,true)
        this.Name <- "theme-table"
        this.Font <- SettingsUi.bodyFont()
        this.TabStop <- true
        this.AccessibleRole <- AccessibleRole.Outline
        library.Controls.AddRange([|create;more|])
        rowMenu.Visible <- false
        rowMenu.PromptFirst <- true
        rowMenu.Chosen.Add(fun index ->
            match menuTarget with
            | Some(theme,side,actions) when index>0 && index<=actions.Length ->
                menuTarget <- None
                actionRequested.Trigger(actions.[index-1],theme,side)
            | _ -> ())
        this.Controls.AddRange([|bar;searchBox;library;expandAll;collapseAll;rowMenu|])
        for control in [library :> Control;create;more] do
            control.MouseDown.Add(fun _ -> stop())
            control.MouseWheel.Add(wheel None)
        expandAll.Click.Add(fun _ -> foldAll false)
        collapseAll.Click.Add(fun _ -> foldAll true)
        bar.changed.Add(scroll)
        bar.MouseDown.Add(fun _ -> stop())
        bar.MouseWheel.Add(wheel None)
        smooth.settled.Add(fun () ->
            let point = wheelPoint
            wheelPoint <- None
            point |> Option.iter(fun pt -> updateHover pt (Control.MouseButtons=MouseButtons.None)))
        this.VisibleChanged.Add(fun _ -> if not this.Visible then stop())
        this.Disposed.Add(fun _ ->
            (smooth :> IDisposable).Dispose()
            release())
        SettingsBindings.followWith settings this "activeTabIndicator" (fun value ->
            indicator <- unbox value
            release()
            this.Invalidate())
        this.SizeChanged.Add(fun _ ->
            release()
            bar.SetBounds(this.Width-bar.Width,header(),bar.Width,viewport())
            layoutActions()
            scroll offset)
        this.GotFocus.Add(fun _ -> this.Invalidate())
        this.LostFocus.Add(fun _ -> this.Invalidate())

    member _.Changed = changed.Publish
    member _.Picked = picked.Publish
    member _.ActionRequested = actionRequested.Publish
    member private _.KeyboardFocus = this.ShowFocusCues
    member _.Selection =
        if cursor<0 then None
        else rows.[cursor].theme |> Option.map(fun theme -> theme,displaySide theme)
    member _.Reload prefs target =
        this.BackColor <- (SettingsColors.current()).surface
        let previous = if cursor<0 then None else Some rows.[cursor].Key
        let oldApplied = applied
        profile <- ThemeService.isDarkFor prefs
        let active = PaletteEditing.selection profile prefs |> Option.defaultValue ThemePresets.customKey
        applied <- active,ThemePresets.variantForProfile profile prefs
        let entries = ThemeRegistry.withCurrent (Some (fst applied)) @ [ThemeDraft.custom prefs]
        catalog <-
            [|for section,label,items in ThemeGallery.groups entries do
                  yield {section=section; title=sprintf "%s  ·  %d" label items.Length; theme=None; secondary=None; top=0}
                  for _,theme in items do
                      if theme.id=fst applied && theme.id<>fst oldApplied then folded <- folded.Remove section
                      let edited = [false;true] |> List.exists(fun d -> PaletteEditing.isEdited d prefs theme.id)
                      let title =
                          if edited then tr (Strings.Appearance.editedPreset (tr theme.name))
                          else tr theme.name
                      let secondary =
                          if ThemeGallery.section theme=ThemeGallery.Family UserTheme then Some DeleteTheme
                          elif edited && ThemeGallery.builtin theme then Some RestoreBuiltinTheme
                          else None
                      let draft = if theme.id=ThemePresets.customKey then theme else ThemeDraft.fromTheme prefs theme
                      yield {section=section; title=title; theme=Some draft; secondary=secondary; top=0}|]
        release()
        let byId id (row:ThemeRow) = row.theme |> Option.exists(fun theme -> theme.id=id)
        let requested = target |> Option.bind(fun id -> catalog |> Array.tryFind (byId id))
        requested |> Option.iter(fun row -> folded <- folded.Remove row.section)
        arrange()
        // Refreshing a wallpaper or applying a choice must not scroll away from
        // the group the user is browsing. Only an explicit jump reveals a row.
        scroll offset
        match requested with
        | Some row -> move (rows |> Array.findIndex(fun visible -> visible.Key=row.Key))
        | None ->
            let current = rows |> Array.tryFindIndex (byId (fst applied))
            let prior = rows |> Array.tryFindIndex(fun row -> Some row.Key=previous)
            let index = if oldApplied=applied then Option.orElse current prior else Option.orElse prior current
            focus (defaultArg index -1)

    /// Find moves to a row in the full library, including a row hidden by a fold.
    member _.FindTheme query step =
        stop()
        let matches =
            catalog |> Array.filter(fun row -> row.theme |> Option.exists (ThemeGallery.matches query))
        if matches.Length=0 then focus -1
        else
            let found =
                if cursor<0 then None
                else matches |> Array.tryFindIndex(fun row -> row.Key=rows.[cursor].Key)
            // An exact ID such as "custom" takes precedence over a partial
            // alias such as "Custom image". Arrow keys still cycle all matches.
            let exact =
                if step<>0 then None
                else matches |> Array.tryFindIndex(fun row ->
                    String.Equals(row.theme.Value.id,query.Trim(),StringComparison.OrdinalIgnoreCase))
            let index =
                match exact,found with
                | Some i,_ -> i
                | _,Some i -> (i+step+matches.Length)%matches.Length
                | _ -> if step<0 then matches.Length-1 else 0
            let row = matches.[index]
            if folded.Contains row.section then
                folded <- folded.Remove row.section
                arrange()
                scroll offset
            move (rows |> Array.findIndex(fun item -> item.Key=row.Key))

    member _.ActivateRow() = activate cursor

    member _.ShowRowMenu() =
        if cursor>=0 && rows.[cursor].theme.IsSome then
            reveal cursor
            showRowMenu cursor (Point(Dpi.scale 30,header()+rows.[cursor].top-offset+rowHeight()/2))

    override _.IsInputKey(key) =
        match key with
        | Keys.Up | Keys.Down | Keys.PageUp | Keys.PageDown | Keys.Home | Keys.End
        | Keys.Left | Keys.Right | Keys.Space | Keys.Enter -> true
        | _ -> base.IsInputKey(key)

    override _.OnKeyDown(e) =
        base.OnKeyDown(e)
        let count = max 1 ((viewport()-heading())/rowHeight()-1)
        match e.KeyCode with
        | Keys.Up -> navigate -1
        | Keys.Down -> navigate 1
        | Keys.PageUp -> navigate -count
        | Keys.PageDown -> navigate count
        | Keys.Home -> move 0
        | Keys.End -> move (rows.Length-1)
        | Keys.Left | Keys.Right when cursor>=0 ->
            let section = rows.[cursor].section
            if folded.Contains section=(e.KeyCode=Keys.Right) then
                toggle section
                reveal cursor
        | Keys.Space | Keys.Enter ->
            activate cursor
            e.SuppressKeyPress <- true
        | _ -> ()

    override _.OnMouseWheel(e) =
        base.OnMouseWheel(e)
        wheel (Some e.Location) e

    override _.OnMouseDown(e) =
        let moving = smooth.scrolling
        stop()
        base.OnMouseDown(e)
        if moving then updateHover e.Location false
        actionHint.Hide()
        pressedAction <- None
        if e.Button=MouseButtons.Left then
            this.Focus() |> ignore
            match hit e.Location with
            | Some index when e.Clicks=1 ->
                match actionAt index e.Location with
                | Some action -> pressedAction <- Some(index,action)
                | None when canActivate index e.X -> activate index
                | None -> ()
            // Windows marks the second quick press as a double-click. Only repeat
            // a fold on the same heading, never pick a preview that moved under it.
            | Some index when cursor=index && rows.[index].theme.IsNone -> activate index
            | _ -> ()

    override _.OnMouseUp(e) =
        base.OnMouseUp(e)
        let pressed = pressedAction
        pressedAction <- None
        if e.Button=MouseButtons.Right then
            hit e.Location |> Option.iter(fun i -> showRowMenu i e.Location)
        match pressed with
        | Some(index,action) when e.Button=MouseButtons.Left && hit e.Location=Some index &&
                                  actionAt index e.Location=Some action ->
            rows.[index].theme |> Option.iter(fun theme -> actionRequested.Trigger(action,theme,displaySide theme))
        | _ -> ()

    override _.OnMouseMove(e) =
        base.OnMouseMove(e)
        // Rows move under a stationary pointer. Resolve the final one only once.
        if smooth.scrolling then wheelPoint <- Some e.Location
        else updateHover e.Location (e.Button=MouseButtons.None)

    override _.OnMouseLeave(e) =
        base.OnMouseLeave(e)
        wheelPoint <- None
        clearHover()
        this.Invalidate()

    override _.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        g.Clear(p.surface)
        let font = SettingsUi.subsectionFont()
        let preview = tr Strings.Themes.preview
        let room = searchBox.Left-Dpi.scale 8
        let split = min (titleWidth()+Dpi.scale 9) (max (room*2/5) (room-TextRenderer.MeasureText(preview,font).Width))
        let title = Rectangle(Dpi.scale 12,0,max 1 (split-Dpi.scale 20),header())
        ThemeUi.text g p.text font (tr Strings.Themes.all) title TextFormatFlags.Left
        ThemeUi.text g p.text font preview (Rectangle(split,0,max 1 (room-split),header())) TextFormatFlags.Left
        let state = g.Save()
        g.SetClip(Rectangle(0,header(),width(),viewport()))
        for i in 0..rows.Length-1 do
            let row = rows.[i]
            if row.top+rowHeight()>offset && row.top<offset+viewport() then
                row.theme |> Option.iter(fun theme -> drawRow g p i row theme (header()+row.top-offset))
        for n in 0..headings.Length-1 do drawHeading g p n
        g.Restore(state)
        use pen = new Pen(p.border)
        let divider = (library.Right+expandAll.Left)/2
        g.DrawLine(pen,divider,Dpi.scale 9,divider,header()-Dpi.scale 9)
        g.DrawLine(pen,0,header()-1,this.Width,header()-1)
        g.DrawRectangle(pen,0,0,this.Width-1,this.Height-1)

type TabThemeGallery(settings:ISettings) as this =
    inherit Form()
    let search = new SettingsSearchInput(tr Strings.Themes.search,false,Name="theme-search",Tag="search-input")
    let searchBox = new SettingsSearchBox(search)
    let create = ThemeGallery.action "theme-new" Strings.Themes.newTheme (ThemeGallery.glyph AddGlyph)
    let more = ThemeUi.choice "theme-more" (tr Strings.Themes.more) [|tr Strings.Themes.more|]
    let table = new ThemeTable(settings,create,more,searchBox)
    let restore = ThemeGallery.action "theme-restore" Strings.Themes.restore UndoIcon
    let close = ThemeUi.button "theme-close" (tr Strings.TabMenu.close)
    let status = new LinkLabel(AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,
                               LinkBehavior=LinkBehavior.HoverUnderline,Margin=Padding.Empty)
    let actions = [|ImportThemeFile; PasteTheme; OpenThemesFolder; ReloadThemes|]
    let mutable history : (AppearancePreferences * AppearancePreferences) option = None
    let mutable lastNotice = ""

    let current() =
        let prefs = settings.appearance
        let dark = ThemeService.isDarkFor prefs
        ThemeDraft.current dark prefs,ThemePresets.variantForProfile dark prefs

    let selected() = table.Selection |> Option.defaultWith current
    let file() =
        table.Selection |> Option.bind(fun (theme,_) -> TabThemeLibrary.tryFile theme.id)

    // Keep the starting pair across successive picks, including the automatic
    // pairing of untouched System profiles. Never overwrite another editor's choice.
    let original prefs =
        match history with
        | Some(before,last) when PaletteEditing.restoreSelection last prefs=prefs && last.presetEdits=prefs.presetEdits &&
                                 last.colorSources=prefs.colorSources ->
            Some(PaletteEditing.restoreSelection before prefs)
        | _ -> None

    let layout() =
        let d = Dpi.scale
        let edge = d 18
        let w,h = this.ClientSize.Width,this.ClientSize.Height
        let top = d 16
        // The auto-sized Close button may need an extra pixel for its font.
        let side = max (d 34) close.PreferredSize.Height
        let y = h-d 17-side
        restore.Size <- Size(side,side)
        let right = ThemeUi.placeRight (w-edge) y side [restore;close]
        let left = edge+d 2
        let line = status.Font.Height+d 2
        status.SetBounds(left,y+(side-line)/2,max 1 (right-left),line)
        table.SetBounds(edge,top,w-edge*2,max 1 (y-d 16-top))

    let feedback text =
        if status.LinkArea.Length>0 then
            status.Text <- lastNotice+"   ·   "+text
            status.LinkArea <- LinkArea(0,lastNotice.Length)
        else status.Text <- text
        layout()

    let selectionChanged() =
        restore.Enabled <- (original settings.appearance).IsSome
        let notice,link =
            let theme,side = current()
            let reason = ThemeUi.overrideNotice settings
            if search.TextLength>0 && table.Selection.IsNone then tr Strings.Themes.noneFound,false
            elif reason<>"" then reason,false
            elif ThemeDraft.variant side theme |> Option.exists ThemeUi.glassUnavailable then tr Strings.Themes.glassFallback,false
            else tr Strings.Themes.inUse+" · "+PaletteEditing.variantLabel side (tr theme.name),true
        if lastNotice<>notice then
            status.Text <- notice
            status.LinkArea <- LinkArea(0,if link then notice.Length else 0)
        lastNotice <- notice
        layout()

    let reload target =
        table.Reload settings.appearance target
        if target.IsNone && search.Focused && not (String.IsNullOrWhiteSpace search.Text) then
            table.FindTheme search.Text 0

    let choose (theme:TabThemeDefinition) =
        let prefs = settings.appearance
        let profile = ThemeService.isDarkFor prefs
        let before = original prefs |> Option.defaultValue prefs
        // For a fixed mode, a choice in the other profile is independent. System
        // mode needs the original pair to decide whether it may link both sides.
        let basis =
            match history with
            | Some(_,last) when last.mode=SystemTheme && prefs.mode=SystemTheme -> before
            | _ -> prefs
        let next =
            if theme.id=ThemePresets.customKey then PaletteEditing.chooseCustom profile basis
            else PaletteEditing.chooseTheme profile theme.id basis
        history <- if next=before then None else Some(before,next)
        settings.updateAppearance(fun _ -> next)
        selectionChanged()

    let restoreOriginal() =
        original settings.appearance |> Option.iter(fun saved ->
            history <- None
            settings.updateAppearance(PaletteEditing.restoreSelection saved)
            reload (Some (fst (current())).id))

    let endFind() =
        search.Clear()
        table.Focus() |> ignore
        if table.Selection.IsNone then reload None else selectionChanged()

    let editor edit (theme:TabThemeDefinition) dark source json =
        let original = if edit then TabThemeLibrary.tryFile theme.id else None
        use dialog = new TabThemeEditor(settings,original,theme,dark,?source=source,startInJson=json,
                                        editBuiltin=(edit && ThemeGallery.builtin theme))
        dialog.ShowDialog(this) |> ignore
        match dialog.Saved with
        | Some id ->
            history <- None
            endFind()
            reload (Some id)
            table.Focus() |> ignore
        | None -> ()

    let report error = SettingsAlert.show AlertKind.Error this.Text (ThemeUi.error error)
    let importText fromClipboard text =
        let dark = ThemeService.currentIsDark()
        match TabThemeLibrary.validate text with
        | Ok theme -> editor false theme dark None fromClipboard
        | Result.Error ThemeFileTooLarge -> report ThemeFileTooLarge
        | Result.Error _ -> editor false (fst (current())) dark (Some text) true

    let chooseFile() =
        use dialog = new OpenFileDialog(Title=tr Strings.Themes.importFile,Filter="JSON (*.json)|*.json",RestoreDirectory=true)
        if dialog.ShowDialog(this)=DialogResult.OK then
            match TabThemeLibrary.read dialog.FileName with
            | Ok source -> importText false source
            | Result.Error error -> report error

    let export (theme:TabThemeDefinition) =
        use dialog = new SaveFileDialog(Title=tr Strings.Themes.exportFile,Filter="JSON (*.json)|*.json",
                                        DefaultExt="json",RestoreDirectory=true,FileName=TabThemeLibrary.exportName theme)
        if dialog.ShowDialog(this)=DialogResult.OK then
            match TabThemeLibrary.export dialog.FileName theme with
            | Ok () -> feedback (IO.Path.GetFileName dialog.FileName)
            | Result.Error error -> report error

    let delete (target:TabThemeFile option) =
        match target with
        | None -> reload None
        | Some item ->
            let confirmed = SettingsAlert.confirm AlertKind.Warning (tr item.definition.name)
                                (tr Strings.Themes.confirmDelete) (tr Strings.Themes.remove) "" []
            if confirmed.IsSome then
                match TabThemeLibrary.delete settings item with
                | Result.Error error -> report error
                | Ok () ->
                    // A revision may already have removed a variant and hidden its shortcut.
                    for id in [item.definition.id; ThemeRegistry.alternateKey item.definition.id] do
                        let key = ChoiceShortcut.key SettingRows.presetId id
                        if settings.hotKey key |> Option.exists ((<>) 0) then settings.setHotKey key 0
                    let references (s:AppearancePreferences) =
                        s.lightPreset=item.definition.id || s.darkPreset=item.definition.id
                    history <- history |> Option.filter(fun (before,last) -> not (references before || references last))
                    reload None

    let restoreBuiltin (theme:TabThemeDefinition) =
        if ThemeGallery.canRestore settings.appearance theme then
            let previous = ThemeRegistry.tryOverride theme.id
            let confirmed = SettingsAlert.confirm AlertKind.Warning (tr theme.name)
                                (tr Strings.Themes.confirmRestore) (tr Strings.Themes.restore) "" []
            if confirmed.IsSome then
                let basis = TabThemeBuiltins.tryFind theme.id |> Option.get
                match TabThemeLibrary.saveBuiltin settings previous basis with
                | Result.Error error -> report error
                | Ok () ->
                    history <- None
                    reload None

    let perform action (theme:TabThemeDefinition,dark) target =
        match action with
        | BrowseThemes -> table.Focus() |> ignore
        | NewTheme ->
            let blank = {TabThemeBuiltins.all.Head with name=Strings.Themes.newTheme}
            editor false blank dark None false
        | EditTheme -> editor true theme dark None false
        | DuplicateTheme ->
            match TabThemeLibrary.duplicate settings theme with
            | Result.Error error -> report error
            | Ok file ->
                endFind()
                reload (Some file.definition.id)
                table.Focus() |> ignore
        | SaveThemeAs -> editor false theme dark None false
        | ImportThemeFile -> chooseFile()
        | PasteTheme -> importText true (Clipboard.GetText())
        | CopyTheme ->
            Clipboard.SetText(TabThemeJson.share theme)
            feedback (tr Strings.Themes.copied)
        | ExportTheme -> export theme
        | OpenThemesFolder ->
            let folder = IO.Directory.CreateDirectory(TabThemeLibrary.folder settings.path)
            use explorer = Diagnostics.Process.Start(Diagnostics.ProcessStartInfo(folder.FullName,UseShellExecute=true))
            ()
        | ReloadThemes ->
            let skipped = TabThemeLibrary.reload settings
            history <- None
            reload None
            if skipped>0 then feedback (sprintf "%s · %d" (tr Strings.Themes.skipped) skipped)
            else feedback (sprintf "%s · %d" (tr Strings.Themes.personal) (ThemeRegistry.files()).Length)
        | DeleteTheme -> delete target
        | RestoreBuiltinTheme -> restoreBuiltin theme

    let runAction action =
        try action() with
        | :? ExternalException | :? IO.IOException | :? UnauthorizedAccessException
        | :? Security.SecurityException as error -> report (ThemeFileFailure error.Message)

    do
        this.SuspendLayout()
        this.Name <- "tab-theme-gallery"
        ThemeUi.setup this ((tr Strings.Themes.browse).TrimEnd('…')) (SettingsUi.defaultWindowSize()) 552 420
        close.Kind <- SettingsButtonKind.Primary
        more.ReplaceItems(Array.append [|tr Strings.Themes.more|] (Array.map ThemeGallery.label actions))
        more.SelectedIndex <- 0
        more.SeparatorsBefore <- [3]
        more.PromptFirst <- true
        more.Borderless <- true
        more.Cursor <- Cursors.Hand
        more.TriggerGlyph <- Some ThemeGallery.ellipsis
        ThemeGallery.hint more
        status.Tag <- "muted"
        status.Font <- ThemeUi.smallFont()
        status.Name <- "theme-status"
        status.LinkClicked.Add(fun _ ->
            endFind()
            reload (Some (fst (current())).id)
            table.Focus() |> ignore)
        this.CancelButton <- close
        this.Controls.AddRange([|table;status;restore;close|])
        search.KeyDown.Add(fun e ->
            match e.KeyCode with
            | Keys.Up | Keys.Down ->
                table.FindTheme search.Text (if e.KeyCode=Keys.Up then -1 else 1)
                e.SuppressKeyPress <- true
            | Keys.Enter when table.Selection.IsSome ->
                table.ActivateRow()
                endFind()
                e.SuppressKeyPress <- true
            | _ -> ())
        search.TextChanged.Add(fun _ ->
            if String.IsNullOrWhiteSpace search.Text then reload None
            else table.FindTheme search.Text 0)
        table.Changed.Add(selectionChanged)
        table.Picked.Add(choose)
        // Act on the hovered row without applying it or moving the keyboard cursor.
        table.ActionRequested.Add(fun (action,theme,side) ->
            let target = TabThemeLibrary.tryFile theme.id
            this.BeginInvoke(Action(fun () ->
                if not this.IsDisposed then runAction (fun () -> perform action (theme,side) target))) |> ignore)
        restore.Click.Add(fun _ -> restoreOriginal())
        close.Click.Add(fun _ -> this.Close())
        create.Click.Add(fun _ -> this.Run NewTheme)
        more.Chosen.Add(fun index ->
            more.SelectedIndex <- 0
            if index>0 then
                let action = actions.[index-1]
                this.BeginInvoke(Action(fun () -> if not this.IsDisposed then this.Run action)) |> ignore)
        this.SizeChanged.Add(fun _ -> layout())
        ThemeUi.bind this (fun () ->
            if (original settings.appearance).IsNone then history <- None
            let colors = SettingsColors.current()
            status.LinkColor <- colors.accentText
            status.VisitedLinkColor <- colors.accentText
            status.ActiveLinkColor <- colors.accent
            reload None)
        this.ResumeLayout(false)
        layout()
        this.Shown.Add(fun _ -> table.Focus() |> ignore)
    member _.Run action = runAction (fun () -> perform action (selected()) (file()))

    override _.ProcessCmdKey(msg:byref<Message>,keys:Keys) =
        if keys=(Keys.Control ||| Keys.F) then
            search.Focus() |> ignore
            search.SelectAll()
            true
        elif keys=Keys.Escape && (search.Focused || search.TextLength>0) then endFind(); true
        elif keys=(Keys.Control ||| Keys.Z) && not search.Focused then restoreOriginal(); true
        elif keys=Keys.F5 then this.Run ReloadThemes; true
        elif keys=(Keys.Control ||| Keys.O) then this.Run ImportThemeFile; true
        elif keys=(Keys.Control ||| Keys.N) then this.Run NewTheme; true
        elif keys=Keys.F2 && table.Selection.IsSome then this.Run EditTheme; true
        elif table.Focused && (keys=Keys.Apps || keys=(Keys.Shift ||| Keys.F10)) && table.Selection.IsSome then table.ShowRowMenu(); true
        elif table.Focused && keys=(Keys.Control ||| Keys.D) && table.Selection.IsSome then this.Run DuplicateTheme; true
        elif table.Focused && keys=Keys.Delete && (file()).IsSome then this.Run DeleteTheme; true
        elif table.Focused && keys=(Keys.Control ||| Keys.C) && table.Selection.IsSome then this.Run CopyTheme; true
        elif table.Focused && keys=(Keys.Control ||| Keys.V) then this.Run PasteTheme; true
        else base.ProcessCmdKey(&msg,keys)

/// Settings and the palette share a single gallery on the main STA.
module TabThemeWindows =
    let mutable private window : TabThemeGallery option = None
    // Show(owner) is modeless. Position the gallery before it becomes visible,
    // then use its final frame size once WinForms has applied the monitor DPI.
    let private position (owner:Form) (dialog:Form) =
        let owned = not (isNull owner) && owner.Visible && owner.WindowState<>FormWindowState.Minimized
        let screen = if owned then Screen.FromControl owner else Screen.FromPoint Cursor.Position
        let work = screen.WorkingArea
        let anchor = if owned && work.IntersectsWith owner.Bounds then owner.Bounds else work
        let fit (size:Size) = Size(min size.Width work.Width,min size.Height work.Height)
        dialog.MinimumSize <- fit dialog.MinimumSize
        let size =
            if owned && owner.WindowState=FormWindowState.Normal then
                fit (Size(max dialog.MinimumSize.Width owner.Width,max dialog.MinimumSize.Height owner.Height))
            else fit dialog.Size
        let x = anchor.Left+(anchor.Width-size.Width)/2 |> min (work.Right-size.Width) |> max work.Left
        let y = anchor.Top+(anchor.Height-size.Height)/2 |> min (work.Bottom-size.Height) |> max work.Top
        dialog.Bounds <- Rectangle(Point(x,y),size)

    let show (owner:Form) settings action =
        let gallery =
            match window with
            | Some existing when not existing.IsDisposed -> existing
            | _ ->
                let dialog = new TabThemeGallery(settings,StartPosition=FormStartPosition.Manual)
                window <- Some dialog
                dialog.FormClosed.Add(fun _ -> window <- None)
                position owner dialog
                dialog.Load.Add(fun _ -> position owner dialog)
                if isNull owner then dialog.Show() else dialog.Show(owner)
                dialog
        if gallery.Enabled then
            // A hidden startup can suppress the first Show while WinForms reports Visible.
            if not gallery.Visible then gallery.Show()
            let native = OS().windowFromHwnd(gallery.Handle)
            if not native.isVisible then native.showNoActivate()
            native.setForegroundOrRestore(true)
            gallery.Activate()
            gallery.Run action
