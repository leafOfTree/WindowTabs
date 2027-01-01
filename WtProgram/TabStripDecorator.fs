namespace Bemo
open System
open System.Drawing
open System.Windows.Forms
open System.Diagnostics
open Bemo.Win32.Forms

module GroupMenu =
    /// Measure the bold state too, so a check never needs a wider label.
    let label (font:Font) (text:string) =
        let value = text.Replace("\t"," ").Replace("\n"," ").Replace("\r"," ")
        let flags = TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding
        let fits (value:string) = TextRenderer.MeasureText(value,font,Size.Empty,flags).Width<=Dpi.scale 240
        let fitted =
            if fits value then value else
            let boundaries = Globalization.StringInfo.ParseCombiningCharacters value
            let prefix i = value.Substring(0,boundaries.[i])+"…"
            let rec longest lo hi =
                if hi-lo<=1 then prefix lo else
                let mid = (lo+hi)/2
                if fits (prefix mid) then longest mid hi else longest lo mid
            longest 0 boundaries.Length
        fitted.Replace("&","&&")

    let icons images windows =
        let iconOf hwnd =
            ThemedContextMenu.destinationIcon hwnd (fun () ->
                try
                    use icon = OS().windowFromHwnd(hwnd).copyIcon IconTypeCodes.ICON_SMALL
                    Some(icon.ToBitmap() :> Image)
                with _ -> None)
        windows |> Seq.choose iconOf |> MenuImages.groupStripLimit 3 images

    let rows (images:ResizeArray<Img>) (groups:(SwitchGroup * int) list) row =
        use font = ThemeMenuRenderer.menuFont()
        use bold = new Font(font,FontStyle.Bold)
        let previews =
            groups |> List.sortBy(fun (_,count) -> count=0)
            |> List.map(fun (group,count) -> group,count,icons images group.groupWindows)
        // Align names across icon strips of different lengths and reserve a check on the left.
        let width = previews |> List.choose(fun (_,_,image) -> image |> Option.map(fun icon -> icon.bitmap.Width))
                             |> List.fold max 0
        let inset = Dpi.scale 20
        previews |> List.map(fun (group,count,preview) ->
            let image = Img(Sz(inset+width,Dpi.scale 16))
            images.Add image
            use g = image.graphics
            preview |> Option.iter(fun icon -> g.DrawImageUnscaled(icon.bitmap,inset,0))
            row (label bold group.groupLabel) (Some image) group count)

module TagMenu =
    let private checkedLabel selected =
        if selected then [MenuFlags.MF_CHECKED;MenuFlags.MF_DEFAULT] else []

    let scopes (service:IWindowTags) choose images =
        let state,total,counts,groups = WindowTags.scopeChoices service
        let row (title:string) image source count =
            let text =
                match source with
                | Some(ScopeGroup _) -> title
                | _ -> sprintf "%s\t%d" title count
            CmiLive(fun () ->
                let selected = service.AltTabScope
                let active = match source with None -> selected.IsEmpty | Some key -> List.contains key selected
                let flags = [ yield MenuItemFlags.staysOpen
                              yield! checkedLabel active
                              if count=0 && source.IsSome && not active then yield MenuFlags.MF_GRAYED ]
                {text=text;image=image;flags=List2(flags);click=fun () -> choose source})
        let count (tag:WindowTag) = counts.TryFind tag.tagId |> Option.defaultValue 0
        let available,empty = state.tags |> List.partition(fun tag -> count tag>0)
        [ yield row (tr Strings.AppRules.allWindows) None None total
          for entry in available @ empty do
              yield row ((WindowTags.label entry).Replace("&","&&")) (TagDot.menuIcon images entry) (Some(ScopeTag entry.tagId)) (count entry)
          if not groups.IsEmpty then
              yield CmiSeparator
              yield CmiDeferred(tr Strings.TabSearch.groups,fun icons ->
                  GroupMenu.rows icons groups (fun title image group count ->
                      row title image (Some(ScopeGroup group.token)) count)) ]

    let scopeMenuWith (service:IWindowTags) choose =
        CmiMarkedSubmenu(tr Strings.Tags.altTab.caption,(fun () -> not service.AltTabScope.IsEmpty),scopes service choose)

    let scopeMenu (service:IWindowTags) =
        scopeMenuWith service (ToggleAltTabSource >> service.Run)

    let followScope (service:IWindowTags) =
        CmiLive(fun () ->
            let flags = [ yield! checkedLabel service.FollowingScope
                          if service.AltTabScope.IsEmpty then yield MenuFlags.MF_GRAYED ]
            {text=tr Strings.Tags.followScope.caption;image=None;flags=List2(flags)
             click=fun () -> service.Run ToggleFollowScope})

    let focus (service:IWindowTags) hwnd =
        let groups = lazy (service.FocusGroups hwnd)
        let hasOtherGroup() = groups.Value |> List.exists(fun (group,_) -> not (List.contains hwnd group.groupWindows))
        let start = StartFocus(FocusGroup hwnd)
        if not service.Focusing && service.Snapshot.tags.IsEmpty && service.AltTabScope.IsEmpty && not (hasOtherGroup()) then
            CmiRegular {text=tr Strings.Tags.focusMenu;image=None;flags=List2();click=fun () -> service.Run start}
        else
            CmiDeferred(tr Strings.Tags.focusMenu,fun _ ->
                let command active label action =
                    CmiLive(fun () ->
                        let flags = if service.Focusing=active then [] else [MenuItemFlags.hidden]
                        {text=tr label;image=None;flags=List2(flags);click=fun () -> service.Run action})
                [ yield command false Strings.Tags.thisGroup start
                  yield command true Strings.Tags.addFocus (ChooseFocusAddition hwnd)
                  if hasOtherGroup() then
                      yield CmiDeferred(tr Strings.TabSearch.groups,fun images ->
                          let checks choices = choices |> List.map(fun (group,chosen) -> group.token,chosen) |> Map.ofList
                          let mutable selected = checks groups.Value
                          let toggle group =
                              service.Run(ToggleFocusGroup group)
                              selected <- checks (service.FocusGroups hwnd)
                          let rows = groups.Value |> List.map(fun (group,_) -> group,group.groupWindows.Length)
                          GroupMenu.rows images rows (fun title image group _ ->
                              CmiLive(fun () ->
                                  let flags =
                                      [ yield MenuItemFlags.staysOpen
                                        match selected.TryFind group.token with
                                        | Some chosen -> yield! checkedLabel chosen
                                        | None -> yield MenuFlags.MF_GRAYED ]
                                  {text=title;image=image;flags=List2(flags);click=fun () -> toggle group})))
                  if not service.Snapshot.tags.IsEmpty then
                      yield command false Strings.Tags.byTag (ChooseFocusTag false)
                  yield followScope service
                  yield command true Strings.Tags.stop.caption EndFocus ])

    /// Both menus refresh the same live counts and keep the editor during a toggle.
    let membership (service:IWindowTags) images targets =
        let state,counts = service.DesktopSnapshot()
        let assigned = targets() |> List.map(WindowTags.onWindow state)
        [ for tag in state.tags do
              let chosen = not assigned.IsEmpty && List.forall (List.contains tag) assigned
              let count = counts.TryFind tag.tagId |> Option.defaultValue 0
              let title = (sprintf "%s\t%d" (WindowTags.label tag) count).Replace("&","&&")
              let flags = checkedLabel chosen
              yield CmiRegular {text=title; image=TagDot.menuIcon images tag
                                flags=List2(MenuItemFlags.staysOpen::flags)
                                click=fun () -> service.Run(ToggleTag(tag.tagId,targets()))}
          yield CmiAdd {prompt=tr Strings.Tags.create; submit=tr Strings.Tags.add
                        accept=fun text -> service.CreateAndAssign(text,targets())
                        fallback=fun () -> service.Run(CreateTag(targets()))} ]

/// A split's place grows out of the edge it takes once the rest is over, as Windows' own snap
/// preview does, for a tab and for a window carried by its title bar alike: a line drawn over
/// the rest lit up every edge a pointer passed on its way.
module PreviewGrow =
    /// How long a fade, a glide or a growth takes, in milliseconds: as long as a split takes to
    /// arm, so that a drop splits only once the place has grown in full.
    let durationMs = float LayoutDwell.armMs
    let ease t = 1.0-(1.0-t)*(1.0-t)*(1.0-t)
    /// Where the place starts: a strip a few pixels wide along the edge it takes, inside it.
    let start (half:Rect) axis side =
        let dpi = Dpi.forPoint (half.left+half.width/2) (half.top+half.height/2)
        SplitGeometry.edgeStrip half axis side (max 2 (Dpi.scaleAt dpi 4))
    /// `t` of the way from `a` to `b`, eased.
    let between (a:Rect) (b:Rect) (t:float) =
        let e = ease (max 0.0 (min 1.0 t))
        let mix (x:int) (y:int) = x+int(Math.Round(float(y-x)*e))
        let l,tp,r,bt = mix a.left b.left,mix a.top b.top,mix a.right b.right,mix a.bottom b.bottom
        Rect(Pt(l,tp),Sz(r-l,bt-tp))

/// Where a dragged tab would go: a clear tint over that place, its edge drawn. Per-pixel
/// layered, so the tint is see-through; the pointer passes through it to the window beneath.
/// It fades in, glides to a new place as the aim moves, and fades out, rather than jumping.
type private LayoutPreview() =
    inherit Form(FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual)
    let durationMs = PreviewGrow.durationMs
    let clock = Stopwatch()
    let ticker = new Timer(Interval=15)
    /// Where it is drawn and how opaque; where it goes and how opaque it ends, and from where.
    let mutable shown,alpha = Rectangle.Empty,0.0
    let mutable fromRect,fromAlpha = Rectangle.Empty,0.0
    let mutable toRect,toAlpha = Rectangle.Empty,0.0
    let mutable drawn : (Rectangle * byte) option = None
    let mutable ticking = false
    /// The picture, drawn once per size: drawn again at every frame of the fade, a pane's worth
    /// of pixels held up the strip's thread, and the drag with it, as the preview came on.
    let surface = new LayeredSurface()
    override _.ShowWithoutActivation = true
    override _.CreateParams =
        let cp = base.CreateParams
        cp.ExStyle <- cp.ExStyle ||| 0x08000000 ||| 0x80 ||| 0x20 ||| WindowsExtendedStyles.WS_EX_LAYERED
        cp
    member private this.draw() =
        let opacity = byte(Math.Round(255.0*alpha))
        if alpha<=0.0 then
            ticker.Stop()
            drawn <- None
            this.Hide()
        elif drawn<>Some(shown,opacity) && shown.Width>0 && shown.Height>0 then
            drawn <- Some(shown,opacity)
            if surface.Size<>shown.Size then
                let accent = SettingsColors.current().accent
                use bitmap = new Bitmap(shown.Width,shown.Height,Imaging.PixelFormat.Format32bppArgb)
                use g = Graphics.FromImage(bitmap)
                use tint = new SolidBrush(Color.FromArgb(70,int accent.R,int accent.G,int accent.B))
                g.FillRectangle(tint,0,0,shown.Width,shown.Height)
                let edge = max 2 (Dpi.scale 2)
                use pen = new Pen(Color.FromArgb(230,int accent.R,int accent.G,int accent.B),float32 edge)
                g.DrawRectangle(pen,float32 edge/2.0f,float32 edge/2.0f,float32(shown.Width-edge),float32(shown.Height-edge))
                surface.Render bitmap
            surface.Update(this.Handle,shown.Location,opacity)
    member private this.step() =
        let t = min 1.0 (clock.Elapsed.TotalMilliseconds/durationMs)
        let eased = 1.0-(1.0-t)*(1.0-t)*(1.0-t)
        let between (a:int) (b:int) = a+int(Math.Round(float(b-a)*eased))
        shown <- Rectangle.FromLTRB(between fromRect.Left toRect.Left,between fromRect.Top toRect.Top,
                                    between fromRect.Right toRect.Right,between fromRect.Bottom toRect.Bottom)
        alpha <- fromAlpha+(toAlpha-fromAlpha)*eased
        if t>=1.0 then ticker.Stop()
        this.draw()
    /// From where it is now to `target` at `opacity`; at once without the system's animations.
    member private this.animate(target:Rectangle, opacity:float) =
        if target<>toRect || opacity<>toAlpha then
            fromRect <- shown
            fromAlpha <- alpha
            toRect <- target
            toAlpha <- opacity
            if SystemInformation.UIEffectsEnabled then
                // Hooked up here: a handler naming the form from its constructor made every
                // member check it was built, those the base constructor calls among them.
                if not ticking then
                    ticking <- true
                    ticker.Tick.Add(fun _ -> this.step())
                clock.Restart()
                ticker.Start()
                this.step()
            else
                shown <- target
                alpha <- opacity
                this.draw()
    /// Shows the place: from nothing it grows out of `from` (fades in there with none); shown
    /// elsewhere, it glides over.
    member this.showAt(bounds:Rectangle, from:Rectangle option, owner:IWin32Window) =
        if not this.Visible then
            let start = defaultArg from bounds
            shown <- start
            alpha <- (if from.IsSome then 1.0 else 0.0)
            toAlpha <- alpha
            toRect <- start
            drawn <- None
            this.Bounds <- start
            this.Show(owner)
        this.animate(bounds,1.0)
    /// Fades out where it is.
    member this.fadeOut() =
        if this.Visible then this.animate(shown,0.0)
    /// Makes the window ahead of its first show, as a drag begins, so the first place offered
    /// comes on without the pause of creating it.
    member this.prepare() = this.Handle |> ignore
    override this.Dispose(disposing) =
        if disposing then
            ticker.Dispose()
            surface.Dispose()
        base.Dispose(disposing)

type TabStripDecorator(group:WindowGroup) as this =
    let os = OS()
    let Cell = CellScope(false, true)
    let isDraggingCell = Cell.create(false)
    /// A window is being carried by its own title bar: hidden tabs come out, as for a tab drag,
    /// so the user sees where it can go.
    let titleBarDragCell = Cell.create(false)
    let dragInfoCell = Cell.create(None)
    /// A tab from another group was dragged in and is still here: dropped, it makes this group one made by hand.
    let mutable joinedByDrag = false
    let dragPtCell = Cell.create(Pt.empty)
    let dropTarget = Cell.create(None)
    let mouseEvent = Event<_>()
    let mutable hideWhenMaximized = false
    let mutable autoHideDefault = Services.settings.getValue("autoHideMode").cast<string>()
    let mutable unified = Services.settings.getValue("tabBarMode")=box "Unified"
    let _ts = TabStrip(this :> ITabStripMonitor)
    let mutable contextMenu : ThemedContextMenu option = None
    let mutable layoutPreview : LayoutPreview option = None
    /// The pane the pointer is over during a drag, as the last preview found it.
    let mutable layoutDrop : LayoutDrop option = None
    /// The tab on top when a drag began here, its tab and where in the strip it sat.
    let mutable dragPartner = IntPtr.Zero
    /// Only a press on a free tab can cover a split that should return on drag-out.
    let mutable dragParked : SplitLayout option = None
    let selection = _ts.tabSelection
    let mutable dragSource : IntPtr option = None
    let mutable dragStartIndex : int option = None
    let mutable dragStartFrame : (IntPtr * OSWindowPlacement * Pt) option = None

    let mutable dragWorkAreas : List2<Rect> option = None

    do this.init()

    member this.ts = _ts
    member private this.mouse = mouseEvent.Publish
    member private this.init() =
        Services.registerLocal(this)
        Services.registerLocal(_ts)
        group.init(this.ts)

        Services.dragDrop.registerTarget(this.ts.hwnd, this:>IDragDropTarget)
        // The group's windows, and the helper windows the strip owns, are its drop surface.
        Services.dragDrop.registerLayoutTarget(this.ts.hwnd, this:>ILayoutDropTarget)
        group.windows.items.iter(fun hwnd -> Services.dragDrop.registerLayoutTarget(hwnd, this:>ILayoutDropTarget))
        group.added.Add(fun hwnd -> Services.dragDrop.registerLayoutTarget(hwnd, this:>ILayoutDropTarget))
        group.removed.Add(fun hwnd -> Services.dragDrop.unregisterLayoutTarget(hwnd, this:>ILayoutDropTarget))
        // The empty pane is owned by nothing, so it is found by its own window.
        // A shortcut's window list, beside the tab in front, as the tab menu's.
        group.pickRequested.Add(fun (axis,side) ->
            let top = group.topWindow
            this.pickBeside(top,group.splitCandidates top,axis,side))
        // The tab menu's commands the strip does, asked for by the palette or a hotkey.
        group.commandRequested.Add(fun command ->
            match command with
            | RenameTab hwnd when group.windows.contains hwnd ->
                // The name is edited on the tab, which a hidden strip has not drawn.
                if group.isIconOnly then group.isIconOnly <- false
                try this.beginRename(hwnd) with _ -> ()
            | CloseOtherTabs hwnd -> this.onCloseOtherWindows hwnd
            | CloseTabsAfter hwnd -> this.onCloseWindowsAfter hwnd
            | CloseAppTabs hwnd -> this.onCloseAllExeWindows (os.windowFromHwnd(hwnd).pid.exeName)
            | CloseAllTabs -> this.onCloseAllWindows()
            | AddExistingWindow -> this.pickExistingWindow()
            | SortTabs -> this.sortTabs()
            | _ -> ())
        group.emptyPaneChanged.Add(fun (previous,current) ->
            if previous<>IntPtr.Zero then Services.dragDrop.unregisterLayoutTarget(previous, this:>ILayoutDropTarget)
            if current<>IntPtr.Zero then Services.dragDrop.registerLayoutTarget(current, this:>ILayoutDropTarget))

        dropTarget.set(Some(new OleDropTarget(this.ts)))
        this.ts.destroying.Add(fun () ->
            layoutPreview |> Option.iter(fun window -> window.Dispose())
            layoutPreview <- None
            dropTarget.value.iter(fun target -> (target :> IDisposable).Dispose())
            dropTarget.set(None))
        
        this.initAutoHide()

        let closeStack() =
            if this.ts.openStackMenu.IsSome then
                contextMenu |> Option.iter(fun menu -> if menu.Visible then menu.Close())
        group.removed.Add(fun _ -> closeStack())
        group.added.Add(fun _ -> closeStack())
        this.ts.dockChanged.Add(closeStack)
        group.zorder.changed.Add(fun () ->
            if this.ts.openStackMenu |> Option.exists(fun tab -> not (List.contains tab this.ts.visibleTabs) || (this.ts.stackMembers tab).Length<2) then closeStack())

        let bindStackDrag (menu:ThemedContextMenu) representative =
            let members = this.ts.stackMembers representative
            menu.DragStackRow(fun index offset size pt ->
                match members |> List.tryItem index with
                | Some(Tab hwnd as tab) when group.windows.contains hwnd && List.contains tab (this.ts.stackMembers representative) ->
                    let info = {sourceInFront=group.windows.contains(os.foreground.hwnd); tab=tab
                                tabOffset=offset; tabSize=size; layout=group.tabLayout}
                    this.beginTabDrag(info,pt,[tab],false,ignore,fromList=true)
                | _ -> ())

        let showMenu (stack:Tab option) pt (items:ResizeArray<Img> -> List2<ContextMenuItem>) =
            let ptScreen = this.ts.toScreen(pt)
            let strip = os.windowFromHwnd(this.ts.hwnd).bounds.Rectangle
            let anchor = stack |> Option.map(fun tab ->
                tab,(this.ts.rowTab tab).Rectangle,Screen.FromPoint(ptScreen.Point).WorkingArea)
            group.bb.write("contextMenuVisible", true)
            try
                contextMenu |> Option.iter(fun menu -> menu.Dispose())
                // Back over the tabs when the menu goes, the pointer has not moved, so the strip
                // looks again before auto-hide decides; it collapsed under the pointer otherwise.
                let menuClosed () =
                    this.ts.openStackMenu <- None
                    this.ts.refreshHover()
                    group.bb.write("contextMenuVisible", false)
                // Choices that keep the menu open refresh their checks immediately.
                let sources = ResizeArray<Img>()
                // While the inline editor releases focus, the foreground can be
                // unset even though this thread has already returned to a group member.
                let ownsFocus hwnd =
                    let active = if hwnd=IntPtr.Zero then WinUserApi.GetActiveWindow() else hwnd
                    active=IntPtr.Zero || group.windows.contains active
                let menu =
                    try
                        new ThemedContextMenu(items sources,menuClosed,ownsFocus,rebuild=items,
                                              ?stackWidth=(anchor |> Option.map(fun (_,r,_) -> r.Width)),
                                              ?stackRoom=(anchor |> Option.map(fun (_,_,area) -> ThemedContextMenu.stackRoom area this.ts.dock strip)),
                                              animateStack=(stack.IsSome && TabReveal.enabled()))
                    finally for image in sources do image.bitmap.Dispose()
                contextMenu <- Some menu
                match anchor with
                | Some(tab,box,area) ->
                    menu.Opened.Add(fun _ -> this.ts.openStackMenu <- Some tab)
                    menu.Disposed.Add(fun _ ->
                        // A replaced menu can be disposed without Closed, or after a new one opened.
                        if contextMenu |> Option.exists(fun current -> obj.ReferenceEquals(current,menu)) then
                            this.ts.openStackMenu <- None)
                    bindStackDrag menu tab
                    menu.ToggleOn(this.ts.hwnd,fun point -> this.ts.tryHit(point)=Some(tab,TabStack))
                    let at = ThemedContextMenu.stackPlacement area menu.PreferredSize this.ts.dock strip box
                    menu.Show(this.ts.hwnd,at.X,at.Y)
                | _ -> menu.Show(this.ts.hwnd,ptScreen.x,ptScreen.y,strip)
            with _ ->
                contextMenu |> Option.iter(fun menu -> menu.Dispose())
                group.bb.write("contextMenuVisible", false)
                reraise()

        let stackItems tab (sources:ResizeArray<Img>) =
            let members = this.ts.stackMembers tab |> List.map(fun t -> t,this.ts.tabInfo t)
            members |> List.mapi(fun index (Tab hwnd as memberTab,info) ->
                let title = if String.IsNullOrWhiteSpace info.text then string (index+1) else info.text
                let icon = Img(ThemedContextMenu.stackIcon info.iconSmall)
                sources.Add icon
                CmiRegular {
                    text=title.Replace("&","&&").Replace("\t"," ").Replace("\r"," ").Replace("\n"," ")
                    image=Some icon
                    flags=if memberTab=tab then List2([MenuFlags.MF_CHECKED]) else List2()
                    click=fun () ->
                        if group.windows.contains hwnd && WinUserApi.IsWindow hwnd then
                            group.tabActivate(memberTab,false)
                }) |> fun items -> List2(items)

        this.ts.stackPress.Add(fun (tab,pt,clicked) ->
            let ptScreen = this.ts.toScreen pt
            let pressed = this.ts.rowTab tab
            let info = { sourceInFront=group.windows.contains(os.foreground.hwnd); tab=tab
                         tabOffset=ptScreen.sub(pressed.location); tabSize=pressed.size; layout=group.tabLayout }
            this.beginTabDrag(info,ptScreen,[tab],true,clicked))
        this.ts.stackMenu.Add(fun (tab,pt) ->
            let same = this.ts.openStackMenu=Some tab
            closeStack()
            if not same then showMenu (Some tab) pt (stackItems tab))
        this.ts.captionMenu.Add(fun (Tab hwnd,pt) -> showMenu None pt (fun _ -> this.buildMenu(hwnd,true)))
        let capturedHwnd = ref None

        this.mouse.Add <| fun(hwnd, btn, action, pt) ->
            match action, btn with
            | MouseDblClick, MouseLeft ->
                let keys = Control.ModifierKeys
                if selection.canDoubleClickRename(keys.HasFlag Keys.Shift,keys.HasFlag Keys.Control) then
                    if group.isIconOnly then group.isIconOnly <- false
                    this.beginRename(hwnd)
            | MouseUp, MouseRight ->
                showMenu None pt (fun _ -> this.contextMenu(hwnd))
            | MouseDown, _ ->
                capturedHwnd := Some(hwnd)
            | MouseUp, MouseMiddle when (Services.settings.getValue("enableMiddleClickClose") :?> bool) ->
                capturedHwnd.Value.iter <| fun capturedHwnd ->
                    if hwnd = capturedHwnd then
                        this.onCloseWindow hwnd
            | _ -> ()
        
        this.ts.dockChanged.Add(fun () -> this.updateTsPlacement())

        group.isMoving.changed.Add(fun () ->
            // A release can leave the frame at exactly its last drag position.
            if not group.isMoving.value then
                dragWorkAreas <- None
                this.updateTsPlacement())
        group.isMaximized.changed.Add(fun () ->
            if unified && this.ts.dock=TabDockTop then this.updateTsPlacement())
        group.bounds.changed.Add <| fun() ->
            this.updateTsPlacement()

        let geometrySubscription = group.geometryChanged.Subscribe(fun () -> this.updateTsPlacement())
        let mutable disposed = false
        let alignmentSubscription = Services.settings.notifyValue "alignment" (fun value ->
            let alignment = value.cast<string>()
            group.invokeAsync(fun () -> if not disposed then this.ts.setDefaultAlignment(alignment)))

        let positionSubscription = Services.settings.notifyValue "tabPosition" (fun value ->
            group.invokeAsync(fun () -> if not disposed then this.ts.setDefaultDock(value.cast<string>())))
        let widthSubscription = Services.settings.notifyValue "tabColumnWidth" (fun value ->
            let width = value.cast<int>()
            group.invokeAsync(fun () -> if not disposed then this.ts.setDefaultWidth width))
        let backgroundSubscription = Services.settings.notifyValue "unifiedBackground" (fun value ->
            group.invokeAsync(fun () -> if not disposed then this.ts.matchCaption <- (value :?> string)="Caption"))
        this.ts.matchCaption <- (Services.settings.getValue("unifiedBackground") :?> string)="Caption"
        let stackSubscription = Services.settings.notifyValue "tabStacking" (fun value ->
            group.invokeAsync(fun () ->
                if not disposed then
                    closeStack()
                    this.ts.stackMode <- value :?> string))
        let unifiedSubscription = Services.settings.notifyValue "tabBarMode" (fun value ->
            group.invokeAsync(fun () ->
                if not disposed then
                    unified <- (value=box "Unified")
                    this.updateTsPlacement()))
        let iconsOnlySubscription = Services.settings.notifyValue "showIconsOnly" (fun value ->
            let iconsOnly = value.cast<bool>()
            group.invokeAsync(fun () -> if not disposed then this.ts.setDefaultIcons iconsOnly))
        // The app's next groups start where its tabs were dragged to.
        this.ts.rowDragged.Add(fun (Tab hwnd,fraction) ->
            group.appPathOf hwnd |> Option.iter(fun path -> AppTabPositions.remember path fraction))

        group.exited.Add <| fun() ->
            contextMenu |> Option.iter(fun menu -> menu.Dispose())
            contextMenu <- None
            disposed <- true
            alignmentSubscription.Dispose()
            positionSubscription.Dispose()
            widthSubscription.Dispose()
            backgroundSubscription.Dispose()
            stackSubscription.Dispose()
            unifiedSubscription.Dispose()
            iconsOnlySubscription.Dispose()
            geometrySubscription.Dispose()
            Services.dragDrop.unregisterTarget(this.ts.hwnd)
            let unregister hwnd = Services.dragDrop.unregisterLayoutTarget(hwnd, this:>ILayoutDropTarget)
            unregister this.ts.hwnd
            group.windows.items.iter unregister
            group.emptyPaneHwnds |> List.iter unregister
    

    member private this.tabSlide =
        dragInfoCell.value.map <| fun dragInfo ->
                let pressed = this.ts.rowTab dragInfo.tab
                let pt = dragPtCell.value.sub(dragInfo.offsetIn(pressed.size))
                dragInfo.tab, (if this.ts.isVertical then pt.y else pt.x)

    member private this.updateTsSlide() =
        this.ts.slide <- this.tabSlide

    member private this.updateTsPlacement() =
        match group.bounds.value with
        | None ->
            this.ts.visible <- false
        | Some frame ->
            let placement,column = this.shownPlacement(frame,group.isMaximized.value)
            let fullWidth = unified && this.ts.dock=TabDockTop
            let radius =
                if not fullWidth then None
                elif group.isMaximized.value then Some 0
                elif placement.showInside then None
                else
                    group.zorder.value.tryHead
                    |> Option.map(fun hwnd -> GroupBorder.windowRadius hwnd frame.Rectangle false -1 |> Dpi.scale)
                    |> Option.defaultValue 0 |> Some
            this.ts.setPlacement(placement, ?unifiedRadius=radius, ?owner=(group.zorder.value.tryHead |> Option.map Tab),
                                 frame=frame, moving=group.isMoving.value, ?column=column)
            group.updateStripVisibility(fullWidth)
        // An empty pane keeps clear of tabs shown inside the title bars, wherever they now are.
        group.refreshSplitChrome()

    member private this.invokeAsync f = group.invokeAsync f
    member private this.invokeSync f = group.invokeSync f

    member this.placement = fst this.placementAndSpan

    /// Where the strip goes and, for a column, the room it has along the side. A column being
    /// dragged sits where the pointer holds it; otherwise where it was dragged to, else aligned.
    member private this.placementAndSpan =
        this.shownPlacement(group.bounds.value.def(Rect()),group.isMaximized.value)

    member private this.shownPlacement(frame:Rect,maximized:bool) =
        this.placementWith(frame,maximized,group.isMoving.value && this.ts.isShownInside.value)

    /// Where the strip would stand in its saved layout, for a window not yet there.
    member private this.placementFor(frame:Rect,maximized:bool) =
        this.placementWith(frame,maximized,false,dropping=true)

    member private this.placementWith(frame:Rect,maximized:bool,keepInside:bool,?dropping:bool) =
        let readAreas() = Mon.all.map(fun m -> m.workRect)
        let areas =
            if not group.isMoving.value then readAreas()
            else
                match dragWorkAreas with
                | Some areas -> areas
                | None ->
                    let areas = readAreas()
                    dragWorkAreas <- Some areas
                    areas
        let decorator =  {
            windowBounds = frame
            monitorBounds = areas
            decoratorHeight = group.tabAppearance.tabHeight
            decoratorHeightOffset = group.tabAppearance.tabHeightOffset
            decoratorIndentFlipped = group.tabAppearance.tabIndentFlipped
            decoratorIndentNormal = group.tabAppearance.tabIndentNormal
        }
        if this.ts.isVertical then
            let dropped = defaultArg dropping (this.ts.isDropFrame frame && not group.isMoving.value && not maximized)
            let width = Dpi.scale (if this.ts.isIconOnly then fst SettingsCatalog.columnWidthRange else this.ts.columnWidth)
            let position = match this.ts.columnSlide with Some fraction -> Some fraction | None -> this.ts.position
            let placed,column = decorator.sideColumn(this.ts.dock,width,this.ts.columnContentHeight,this.ts.foldedColumnHeight,
                                                      this.ts.getAlignment TabUp,maximized,position,dropped)
            placed,Some column
        else
            let placement =
                if this.ts.dock = TabDockBottom then decorator.bottomPlacement(this.ts.rowContentWidth,keepInside)
                elif unified && maximized then decorator.maximizedTopPlacement(hideWhenMaximized)
                else decorator.topPlacement(this.ts.rowContentWidth,keepInside,unified)
            placement,None

    member private this.tabLanding(drag:TabDragInfo, pointer:Pt, window:Window) =
        let frame = Rect(group.layoutFrame.location,window.visibleBounds.size)
        if this.ts.isVertical then frame.location
        else
            let placement,_ = this.placementFor(frame,false)
            let offset = this.ts.dropOffset(drag,placement)
            let x = pointer.x - (placement.bounds.x-frame.x) - offset.x
            let placed = DragOutPlacement.reachable (Mon.all.list |> List.map(fun m -> m.workRect)) (Rect(Pt(x,frame.y),frame.size))
            this.ts.anchorDrop placed
            placed.location

    /// Place the new group using its own final tab order, width and dock.
    member this.landBatch(drag:TabDragInfo, pointer:Pt, ?split:SplitLayout, ?splitFrame:Rect) =
        if this.ts.tabs.contains drag.tab && group.windows.contains group.topWindow then
            DragOutPlacement.monitorAt pointer |> Option.iter(fun monitor ->
                let window = os.windowFromHwnd group.topWindow
                let bounds,visible = window.bounds,window.visibleBounds
                let work = monitor.workRect
                let splitLayout =
                    split |> Option.bind(fun layout ->
                        match SplitView.prune group.windows.contains (Split layout) with
                        | Split pruned -> Some pruned
                        | _ -> None)
                let rawSize =
                    match splitLayout,splitFrame with
                    | Some _,Some full when not full.isEmpty -> full.size
                    | Some _,_ when not group.layoutFrame.isEmpty -> group.layoutFrame.size
                    | _ -> visible.size
                let size = DragOutPlacement.size rawSize work
                let measure (frame:Rect) =
                    let strip,_ = this.placementFor(frame,false)
                    let tab = this.ts.dropTabBounds(drag,strip)
                    let area = tab.move(strip.bounds.x,strip.bounds.y)
                    area.location.add(drag.offsetIn area.size),area
                let frame = DragOutPlacement.place pointer size work (Mon.all.list |> List.map(fun m -> m.workRect)) measure
                this.ts.anchorDrop frame
                match splitLayout with
                | Some layout ->
                    group.landSplit(layout,frame)
                    let focus = SplitView.focusedWindow layout |> Option.filter group.windows.contains |> Option.defaultValue group.topWindow
                    let target = os.windowFromHwnd focus
                    target.raise()
                    group.tabActivate(Tab focus,true)
                | None ->
                    let border,extra =
                        if window.isMaximized || window.isMinimized then Pt(),Sz()
                        else visible.location.sub(bounds.location),Sz(bounds.width-visible.width,bounds.height-visible.height)
                    let origin = frame.location.sub(border).sub(DragOutPlacement.workspaceOffset frame)
                    window.setPlacement({ window.placement with showCmd=ShowWindowCommands.SW_SHOWNOACTIVATE
                                                                rcNormalPosition=Rect(origin,Sz(frame.width+extra.width,frame.height+extra.height)) })
                    // Placement preserves z-order. Raise the landed group even if Windows refuses focus.
                    window.raise()
                    group.tabActivate(Tab window.hwnd,true))

    member this.beginRename(hwnd) =
        let tab = Tab(hwnd)
        let offset, sprite =
            this.ts.tabSprites.pick <| fun (tabOffset, tabSprite) ->
                if tabSprite.id = tab then Some(tabOffset, tabSprite) else None
        let text = Rect(sprite.textLocation.add(offset), sprite.textSize)
        // The font the tab draws its name in, so the name does not change size when editing starts.
        let font = TabMetrics.font group.tabAppearance.tabHeight FontStyle.Regular
        let highContrast = SystemInformation.HighContrast
        let fill = if highContrast then SystemColors.Window else sprite.fillColor
        let ink = if highContrast then SystemColors.WindowText else sprite.solidTextColor
        // The outline of a focused field, in the colour the selected name is drawn with.
        let accent = SettingsColors.current().accent
        // The field starts this far left of the name, so the name stays where the tab drew it.
        let padding = Dpi.scale 4
        let height = min text.size.height (max (font.Height + Dpi.scale 2) (min (text.size.height - Dpi.scale 4) (font.Height + Dpi.scale 6)))
        let top = text.location.y + (text.size.height - height) / 2
        let strip = this.placement.bounds
        // Without the window handle a debugger session shows in front, which is not part of the name.
        let name = group.tabName hwnd
        /// Wide enough for the whole name and the caret after it, and never narrower than the
        /// tab's own text area or room for a short name; only one tab is edited, so it may cover
        /// its neighbours, but it stays on the strip.
        let widthFor (value:string) =
            let measured = TextRenderer.MeasureText(value + " ", font, Size.Empty, TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix).Width
            min strip.size.width (List.max [text.size.width + padding; Dpi.scale 120; measured + 2 * padding])
        let form = new FloatingTextBox()
        form.Text <- tr Strings.Commands.renameTab.caption
        form.BackColor <- fill
        let box = form.textBox
        box.AccessibleName <- form.Text
        box.AccessibleDescription <- tr Strings.Commands.renameTab.description
        box.BorderStyle <- BorderStyle.None
        box.Font <- font
        box.BackColor <- fill
        box.ForeColor <- ink
        /// Starts at the name; a name too long to fit there moves the field left along the strip.
        let place width =
            let left = max 0 (min (text.location.x - padding) (strip.size.width - width))
            form.Location <- Pt(left, top).add(strip.location).Point
            form.SetSize(Size(width, height))
            box.SetBounds(padding, (height - font.Height) / 2, width - 2 * padding, font.Height)
            form.Invalidate()
        place (widthFor name)
        // A name that grows past the field widens it; one that shrinks leaves it as it is.
        box.TextChanged.Add <| fun _ ->
            let width = widthFor box.Text
            if width > form.Width then place width
        // No inner margins: the field's own padding already places the text.
        WinUserApi.SendMessage(box.Handle, 0xD3, IntPtr(3), IntPtr.Zero) |> ignore
        form.Paint.Add <| fun e ->
            use pen = new Pen(accent)
            e.Graphics.DrawRectangle(pen, 0, 0, form.ClientSize.Width - 1, form.ClientSize.Height - 1)
        // Windows 11 rounds the field and draws its outline smoothly; earlier versions keep the painted square one.
        let window = os.windowFromHwnd(form.Handle)
        window.dwmSetAttribute 33 3
        window.dwmSetAttribute 34 (ColorTranslator.ToWin32(accent))
        box.KeyPress.Add <| fun e ->
            if e.KeyChar = char(Keys.Enter) then
                // Handled, so the edit control does not beep at a key it has no use for.
                e.Handled <- true
                // An empty name, or the window's own, is no name of the user's: the tab follows the
                // window again. A name left as it was changes nothing, so it is not marked renamed.
                let typed = box.Text
                let newName = if typed.Length = 0 || typed = group.windowName hwnd then None else Some typed
                if newName <> Services.program.getWindowNameOverride hwnd then group.setTabName(hwnd, newName)
                form.Close()
            elif e.KeyChar = char(Keys.Escape) then
                e.Handled <- true
                form.Close()
        box.Text <- name
        box.SelectionStart <- 0
        box.SelectionLength <- name.Length
        form.textBox.LostFocus.Add <| fun _ ->
            form.Close()
        group.bb.write("renamingTab", true)
        form.Closed.Add <| fun _ ->
            group.bb.write("renamingTab", false)
        form.Disposed.Add <| fun _ -> font.Dispose()
        form.Show()

    member private this.onCloseWindow hwnd =
        os.windowFromHwnd(hwnd).close()

    /// Closing tabs together leaves the pinned ones, as a browser does.
    member private this.closeTogether (hwnds:List2<IntPtr>) =
        hwnds.where(PinnedTabs.contains >> not).iter this.onCloseWindow

    member private this.onCloseOtherWindows hwnd =
        let visible = group.navigationOrder
        if List.contains hwnd visible then this.closeTogether(List2(List.filter ((<>) hwnd) visible))

    member private this.onCloseWindowsAfter hwnd =
        this.closeTogether(List2(TabOrder.after group.navigationOrder hwnd))

    member private this.onCloseAllExeWindows exeName =
        let matchesExe hwnd = os.windowFromHwnd(hwnd).pid.exeName = exeName
        this.closeTogether(group.windows.items.where(matchesExe))

    member private this.onCloseAllWindows() =
        this.closeTogether group.windows.items

    /// Use the title and pin state already displayed by the strip when checking menu availability.
    member private this.sortKey hwnd =
        let info = this.ts.tabInfo(Tab hwnd)
        not info.isPinned,os.windowFromHwnd(hwnd).pid.exeName,info.text

    member private this.compareKeys((afterPinned,app,title),(otherAfterPinned,otherApp,otherTitle)) =
        let byPin = compare afterPinned otherAfterPinned
        if byPin<>0 then byPin else
        let comparer = StringComparer.CurrentCultureIgnoreCase
        let byApp = comparer.Compare(app,otherApp)
        if byApp<>0 then byApp else comparer.Compare(title,otherTitle)

    member private this.sortedTabs() =
        group.lorder.list
        |> List.map(fun hwnd -> hwnd,this.sortKey hwnd)
        |> List.sortWith(fun (_,a) (_,b) -> this.compareKeys(a,b))
        |> List.map fst

    member private this.tabsInOrder() =
        group.lorder.list |> Seq.map this.sortKey |> Seq.pairwise |> Seq.forall(fun pair -> this.compareKeys(pair)<=0)

    /// One move per tab out of place, each announced as a dragged tab's is.
    member private this.sortTabs() =
        this.sortedTabs() |> List.iteri(fun index hwnd ->
            if group.lorder.list.[index]<>hwnd then this.ts.moveTab(Tab(hwnd),index))

    /// The split's menu, from the button between its two tabs.
    /// The menu of the split a seam button stands for, the one parting its tab from the pane tab
    /// before it; without a button, the focused pane's split.
    /// The window list over the group; the window picked goes on `side` of the tab `beside`.
    member private this.pickBeside(beside:IntPtr, entries, axis:SplitAxis, side:Side) =
        match Services.tryGet<ISplitPanePicker>() with
        | Some picker when not(List.isEmpty entries) ->
            picker.showWithin(group.layoutFrame.Rectangle,tr Strings.TabMenu.splitSearch,entries,fun chosen -> group.placeBeside(beside,chosen,axis,side))
        | Some _ -> Notice.show (tr Strings.TabMenu.split) (tr Strings.TabMenu.splitNoWindows)
        | None -> ()

    member private this.pickExistingWindow() =
        let prompt = String.Format(tr Strings.TabMenu.addToWindowGroup,group.tabName group.topWindow)
        let entries = Services.program.windowCandidates (Some this.ts.hwnd)
        match Services.tryGet<ISplitPanePicker>() with
        | Some picker when not entries.IsEmpty ->
            let target = this.ts.hwnd
            picker.showForMerge(target,prompt,tr Strings.TabMenu.addSelectedCount,entries,fun hwnd -> Services.desktop.addExistingWindow(target,hwnd))
        | Some _ -> Notice.show prompt (tr Strings.TabMenu.splitNoWindows)
        | None -> ()

    member private this.showSplitMenu(ptScreen:Pt, button:IntPtr option) =
        let target = button |> Option.map group.layoutFor |> Option.defaultValue group.layout
        let execute command =
            match button with
            | Some hwnd -> group.executeForPane(hwnd,command)
            | None -> group.execute command
        let items =
            let parting =
                button |> Option.bind(fun owner ->
                    SplitView.layoutOf target |> Option.bind(fun layout ->
                        let panes = group.lorder.list |> List.filter(fun hwnd -> SplitView.contains hwnd layout)
                        List.tryFindIndex ((=) owner) panes |> Option.filter(fun index -> index>0)
                        |> Option.bind(fun index -> SplitView.commonSplit panes.[index-1] owner layout)))
            match parting with
            | Some(path,axis) -> SplitMenu.ofSplit axis (match target with Parked _ -> true | _ -> false) (Some path) execute
            | None -> SplitMenu.items target execute
        if items.count>0 then
            contextMenu |> Option.iter(fun menu -> menu.Dispose())
            group.bb.write("contextMenuVisible", true)
            let menuClosed () =
                this.ts.refreshHover()
                group.bb.write("contextMenuVisible", false)
            try
                let menu = new ThemedContextMenu(items,menuClosed,group.windows.contains)
                contextMenu <- Some menu
                button |> Option.iter(fun hwnd ->
                    menu.ToggleOn(this.ts.hwnd,fun point -> this.ts.tryHit(point)=Some(Tab hwnd,TabSplit)))
                menu.Show(this.ts.hwnd,ptScreen.x,ptScreen.y,os.windowFromHwnd(this.ts.hwnd).bounds.Rectangle)
            with _ ->
                // A menu that never showed must not keep auto-hide off.
                contextMenu |> Option.iter(fun menu -> menu.Dispose())
                contextMenu <- None
                group.bb.write("contextMenuVisible", false)
                reraise()

    member private this.contextMenu(hwnd) = this.buildMenu(hwnd,false)

    member private this.stackItems(hwnd,windows) =
        let tab = Tab hwnd
        let source:StackMenu.Source = {
            mode=this.ts.stackMode
            byApp=this.ts.stackByApp
            toggleByApp=(fun () -> if group.windows.contains hwnd then this.ts.toggleStackByApp())
            groups=(fun () -> this.ts.stackGroups)
            canEdit=this.ts.canEditStack
            edit=(fun operation -> if group.windows.contains hwnd then this.ts.editStack operation |> ignore)
            name=(fun t -> (this.ts.tabInfo t).text)
            icon=(fun t -> Some(ThemedContextMenu.stackIcon (this.ts.tabInfo t).iconSmall :> Image))
            style=this.ts.stackStyle tab
            setStyle=(fun style -> if group.windows.contains hwnd then this.ts.setStackStyle(tab,style)) }
        StackMenu.items source tab (List.map Tab windows)

    member private this.buildMenu(hwnd,background) =
        let checkedFlag(isChecked) = if isChecked then List2([MenuFlags.MF_CHECKED]) else List2()
        let grayed(isGrayed) = if isGrayed then List2([MenuFlags.MF_GRAYED]) else List2()
        // Ticked while on, as the menu's other switches are, under one name: the one the
        // setting and the palette's command go by.
        let iconOnlyItem = CmiRegular({
            text = tr Strings.TabMenu.showIconsOnly
            image = None
            click = fun() -> group.isIconOnly <- group.isIconOnly.not
            flags = checkedFlag(group.isIconOnly)
        })
        let window = os.windowFromHwnd(hwnd)
        let pid = window.pid
        let exeName = pid.exeName
        let processPath = pid.processPath
        let state = Services.program.tabMenuState processPath

        // A right click outside the marks still addresses just the tab under the pointer.
        let visible = group.navigationOrder
        let selected = if background then [hwnd] else selection.contextTargets(visible,hwnd)
        let multiple = selected.Length>1
        let live() = selected |> List.filter group.windows.contains
        let apply action = live() |> List.iter action
        let common get =
            match live() |> List.map get |> List.distinct with
            | [value] -> value
            | _ -> None
        let pinned = selected |> List.forall PinnedTabs.contains
        let pinTabItem =
            CmiRegular({
                text =
                    if multiple then tr (if pinned then Strings.TabMenu.unpinTab else Strings.TabMenu.pinTab)
                    else tr (if pinned then Strings.Commands.unpinTab.caption else Strings.Commands.pinTab.caption)
                image = None
                click = fun() -> group.setTabsPinned(selected, not pinned)
                flags = List2()
            })

        let windowBehaviorMenu =
            let item label enabled command =
                CmiRegular({ text=tr label; image=None; click=(fun () -> group.run command)
                             flags=if group.canChangeWindowBehavior then (checkedFlag enabled).append(MenuItemFlags.staysOpen) else grayed true })
            CmiPopUp({
                text=tr Strings.TabMenu.windowBehavior
                image=None
                items=List2([
                    item Strings.TabMenu.keepWindowSizes group.keepWindowSizes ToggleKeepWindowSizes
                    item Strings.TabMenu.transparentMode group.transparentMode ToggleInactiveOffScreen
                    CmiNote(tr Strings.TabMenu.transparentModeNote)
                ])
            })

        let borderMenu =
            CmiRegular({text=tr Strings.TabMenu.borderEdit; image=None; flags=List2()
                        click=fun () -> BorderEditor.show group (Win32Helper.GetVisibleWindowRectangle hwnd)})

        let followGlobal choices value inherited command =
            let label =
                choices |> List.tryPick(fun (text,key) -> if key=value then Some(Strings.TabMenu.useGlobalValue text) else None)
                |> Option.defaultValue Strings.TabMenu.useGlobalBorder
            CmiRegular({text=tr label; image=None; flags=checkedFlag inherited
                        click=fun () -> group.run command})

        let positionItem =
            let choices = List.zip (SettingsCatalog.choiceLabels "tab-position") [TabDockTop;TabDockBottom;TabDockLeft;TabDockRight]
            let item (text,dock) = CmiRegular({
                text=tr text; image=None; flags=checkedFlag(this.ts.dockChoice=Some dock)
                click=fun () -> this.ts.dock <- dock })
            // Under a line, as the alignments' is: how to drag, dimmed as a line that is not a choice.
            let hint = CmiRegular({ text=tr Strings.TabMenu.dragToChangePosition; image=None; flags=grayed true; click=ignore })
            CmiPopUp({ text=tr Strings.Settings.tabPosition.caption; image=None
                       items=List2([
                           yield! List.map item choices
                           yield CmiSeparator
                           yield followGlobal choices this.ts.globalDock this.ts.dockChoice.IsNone UseGlobalDock
                           yield hint
                       ]) })

        let alignmentItem =
            let direction = if this.ts.isVertical then TabUp else this.ts.direction
            let currentAlignment = this.ts.getAlignment direction
            // Tabs dragged to a place of their own are on no alignment.
            let placed = this.ts.position.IsSome
            let setAlignment newAlignment = fun() -> group.chooseAlignment(newAlignment, hwnd)

            let alignmentMenuItem(text,alignment) = CmiRegular({
                text = tr text
                image = None
                flags = checkedFlag(not placed && not this.ts.inheritsAlignment && currentAlignment = alignment)
                click = setAlignment alignment
            })
            let choices = List.zip (SettingsCatalog.alignmentLabels this.ts.isVertical) [TabLeft;TabCenter;TabRight]
            let reset = followGlobal choices this.ts.globalAlignment (not placed && this.ts.inheritsAlignment) UseGlobalAlignment
            CmiPopUp({
                text = tr Strings.Settings.tabAlignment.caption
                image = None
                items =
                    // Under a line, in line with the alignments: the dragged place ticked as they
                    // are, or else how to drag, dimmed as a line that is not a choice.
                    let dragged = CmiRegular({
                        text = tr (if placed then Strings.TabMenu.draggedPlace else Strings.TabMenu.dragToPlace)
                        image = None
                        flags = if placed then checkedFlag true else grayed true
                        click = ignore })
                    List2(List.map alignmentMenuItem choices @ [CmiSeparator; reset; dragged])
            })

        let autoHideItem =
            let currentMode = group.behavior.autoHide
            let choices = List.zip (SettingsCatalog.choiceLabels "auto-hide-tabs") ["Never";"Maximized";"Always"]
            let reset = followGlobal choices autoHideDefault currentMode.IsNone UseGlobalAutoHide
            let autoHideMenuItem(text,mode:string) = CmiRegular({
                text = tr text
                image = None
                flags = checkedFlag(currentMode = Some mode)
                click = fun() -> group.bb.write("autoHideMode", mode)
            })
            CmiPopUp({
                text = tr Strings.Settings.autoHide.caption
                image = None
                items = List2(List.map autoHideMenuItem choices @ [CmiSeparator; reset])
            })

        // Read on each opening so changes made in the command palette appear immediately.
        let withShortcut key label =
            let shortcut = SettingsShortcut.text key
            tr label + (if shortcut = "" then "" else "\t" + shortcut)

        let newTabItem =
            CmiRegular({
                text = withShortcut state.newTabKey Strings.TabMenu.newTab
                flags = List2()
                image = None
                click = fun() -> Services.program.newTab hwnd
            })

        let sortTabsItem =
            CmiRegular({
                text = tr Strings.TabMenu.sortTabs
                image = None
                click = fun() -> this.sortTabs()
                flags = grayed(this.tabsInOrder())
            })

        // A window is chosen first and goes straight beside the clicked tab, so no empty pane
        // waits for one: the list opens over the group, and Esc leaves things as they were.
        let candidates = lazy(group.splitCandidates hwnd)
        let pickItem text axis side =
            CmiRegular({text=tr text;image=None;flags=List2();click=fun () -> this.pickBeside(hwnd,candidates.Force(),axis,side)})
        // In a split, the same commands as a divider's menu, the direction switched by one item
        // as there; with none, they would all be greyed out, so they are left out.
        let splitItems = SplitMenu.items (group.layoutFor hwnd) (fun command -> group.executeForPane(hwnd,command))
        // The clicked tab with the one after it, as the command does for the tab in front, so it
        // takes no choosing; greyed with no other tab to take.
        let splitWithNextItem =
            CmiRegular({
                text = withShortcut state.splitNextKey Strings.Commands.splitWithNext.caption
                image = None
                flags = grayed((group.splitPartner hwnd).IsNone)
                click = fun () -> group.splitWithNextOf hwnd
            })
        let moveCaption = tr (if multiple then Strings.TabMenu.moveSelected else Strings.Commands.moveTabToGroup.caption)
        let targets images =
            use font = ThemeMenuRenderer.menuFont()
            Services.program.moveTabTargets selected |> List.map(fun (label,windows,move) ->
                let image = GroupMenu.icons images windows
                CmiRegular {text=GroupMenu.label font label;image=image;flags=List2();click=move})
        let moveMenu = CmiDeferred(moveCaption,fun sources ->
            match targets sources with
            | [] -> [CmiRegular {text=tr Strings.TabSearch.noGroups;image=None;flags=grayed true;click=ignore}]
            | rows -> rows)
        let splitMenu = CmiPopUp({text=tr Strings.TabMenu.split;image=None;items=List2([
            yield splitWithNextItem
            yield pickItem Strings.TabMenu.splitPickRight SideBySide Second
            yield pickItem Strings.TabMenu.splitPickLeft SideBySide First
            yield pickItem Strings.TabMenu.splitPickAbove Stacked First
            yield pickItem Strings.TabMenu.splitPickBelow Stacked Second
            if splitItems.count>0 then
                yield CmiSeparator
                yield! splitItems.list
        ])})

        let combineIconsInTaskbar =
            CmiRegular({
                text = tr Strings.TabMenu.combineTaskbarIcons
                image = None
                click = fun() -> Services.desktop.restartGroup(group.hwnd, Some group.isSuperBarEnabled.not)
                flags = checkedFlag(group.isSuperBarEnabled)
            })
        // A tick alone read as combined while each window kept its own button (#84).
        let combineBlockedItem =
            if not group.isSuperBarEnabled then None
            else
                TaskbarCombineStates.tryGet group.hwnd |> Option.filter TaskbarCombineStates.isBlocked |> Option.map(fun state ->
                    let text =
                        match state with
                        | DifferentPermissions -> Strings.TabMenu.combineBlockedPermissions
                        | DesktopUnknown -> Strings.TabMenu.combineBlockedDesktop
                        | _ -> Strings.TabMenu.combineBlockedPlacement
                    CmiNote(tr text))

        let renameTabItem =
            CmiRegular({
                text = withShortcut state.renameTabKey Strings.TabMenu.renameTab
                image = None
                flags = List2()
                click = fun() ->
                    this.beginRename(hwnd)
            })
        let colorMenu = CmiDeferred(tr Strings.Settings.tabColors,fun images ->
            let remembered = not multiple && AppTabColors.remembered processPath
            let currentColor = common group.tabColor
            let dark = Theme.darkBar group.tabAppearance.tabNormalBgColor
            let saveAppColor color = AppTabColors.save processPath color
            let title = if multiple then "" else TabTitleColors.editableTitle hwnd
            let titleRemembered = not multiple && TabTitleColors.remembered title
            let partChoice = TabTitleColors.partChoice hwnd title currentColor
            // The group's own colour, while it keeps one: a colour chosen goes to the group too.
            let groupColor = if multiple then None else Services.program.getGroupColor hwnd
            let keepsGroupColor = not multiple && Services.program.canKeepGroupColor hwnd
            let clearable = TabColorActions.canClear selected remembered titleRemembered groupColor.IsSome
            let setColor color = selected |> List.map(fun tab -> tab,color) |> group.setTabColors
            let choose color =
                setColor (Some color)
                if not multiple then
                    AppTabColors.chosen processPath color
                    TabTitleColors.chosen title color
                    if groupColor.IsSome then Services.program.setGroupColor(hwnd,Some color)
            // A colour chosen keeps the menu up, its swatch ticked, so the colour can be remembered
            // for the app or the group right after; so does either of those, so both can be.
            let staysOpen = List2([MenuItemFlags.staysOpen])
            let colorItems =
                let palette = Theme.tabPalette dark
                Theme.tabColorOrder |> List.map(fun index ->
                    let color = palette.[index]
                    let chosen = currentColor=Some(PaletteColor index)
                    // As wide as the menu's gutter, which every themed menu keeps.
                    let size = ThemeMenuRenderer.gutterSize()
                    let image = Img(if chosen then MenuImages.colorTabChosen size.Width size.Height color
                                    else MenuImages.colorTab size.Width size.Height color (tr Strings.Settings.tabColorSample))
                    images.Add(image)
                    CmiRegular({text=tr Strings.Settings.tabColorNames.[index];image=Some image
                                flags=(checkedFlag chosen).appendList staysOpen
                                click=fun() -> if chosen then setColor None else choose (PaletteColor index)}))
                // The colours tabs are given automatically, then the ones only picked by hand.
                |> List.splitAt Theme.automaticColorCount |> fun (main,more) -> main @ [CmiSeparator] @ more
            colorItems @ [
                CmiSeparator
                CmiRegular({text=tr Strings.Settings.customTabColor;image=None;flags=List2();click=fun() ->
                    let initial = currentColor |> Option.map(Theme.colorToken dark) |> Option.defaultValue (FixedColor Color.SteelBlue)
                    // The tab takes each colour as it is picked; Cancel or Esc gives it back the one it had.
                    let previous = live() |> List.map(fun tab -> tab,Services.program.getTabColorOverride tab)
                    let mutable last = initial
                    ColorPicker.show (Win32Helper.GetVisibleWindowRectangle hwnd) (dark,initial)
                        (fun color -> last <- color; setColor (Some(Theme.colorChoice color)))
                        (fun kept ->
                            if kept && (multiple || last<>initial) then choose (Theme.colorChoice last)
                            else group.setTabColors previous)})
                if not multiple then
                    // Multi-selection edits never replace a remembered title, app or group colour.
                    CmiRegular({text=tr Strings.Settings.rememberTitleColor;image=None
                                flags=(checkedFlag titleRemembered).appendList staysOpen |> fun flags -> if String.IsNullOrWhiteSpace title || (not titleRemembered && currentColor.IsNone) then flags.append(MenuFlags.MF_GRAYED) else flags
                                click=fun() -> TabTitleColors.save title (if titleRemembered then None else currentColor)})
                    // Opening the prompt closes the menu. Forgetting a match just refreshes its tick.
                    let part = partChoice |> Option.bind fst
                    let label = tr (Strings.Settings.titlePartColorLabel part)
                    CmiRegular({text=label.Replace("&","&&");image=None
                                flags=if part.IsSome then (checkedFlag true).appendList staysOpen else grayed partChoice.IsNone
                                click=fun () -> partChoice |> Option.iter(fun (_,run) -> run())})
                    CmiRegular({text=tr Strings.Settings.rememberTabColor;image=None
                                flags=(checkedFlag remembered).appendList staysOpen |> fun flags -> if not remembered && currentColor.IsNone then flags.append(MenuFlags.MF_GRAYED) else flags
                                click=fun() -> saveAppColor (if remembered then None else currentColor)})
                    CmiRegular({text=tr Strings.Settings.rememberGroupColor;image=None
                                flags=(checkedFlag groupColor.IsSome).appendList staysOpen |> fun flags -> if not keepsGroupColor || (groupColor.IsNone && currentColor.IsNone) then flags.append(MenuFlags.MF_GRAYED) else flags
                                click=fun() -> Services.program.setGroupColor(hwnd,(if groupColor.IsSome then None else currentColor))})
                CmiRegular({text=tr Strings.Settings.clearTabColor;image=None;flags=grayed (not clearable);click=fun() ->
                    if not multiple then
                        saveAppColor None
                        TabTitleColors.save title None
                        Services.program.setGroupColor(hwnd,None)
                    setColor None})
                CmiSeparator
                CmiRegular({text=tr Strings.Settings.manageTitleColors;image=None;flags=List2()
                            click=fun () -> TabTitleColors.manage hwnd})])
        let restoreTabNameItem =
            CmiRegular({
                text = tr Strings.TabMenu.restoreTabName
                image = None
                click = fun() -> apply (fun tab -> group.setTabName(tab, None))
                flags = List2()
            })
        let isTabbingEnabled = state.tabsEnabled
        let enableTabsItem =
            CmiRegular({
                text = tr Strings.TabMenu.enableTabs
                image = None
                click = fun() -> AppTabbing.setEnabled [processPath] isTabbingEnabled.not
                flags = checkedFlag(isTabbingEnabled)
            })

        let shortcutsEnabled = ShortcutRules.enabled processPath
        let shortcutsItem = CmiRegular({ text=tr Strings.TabMenu.tabShortcuts; image=None; flags=checkedFlag shortcutsEnabled
                                         click=fun() -> ShortcutRules.setEnabled processPath (not shortcutsEnabled) })
        let numberEnabled = NumberShortcutRules.enabled processPath
        let numberItem = CmiRegular({ text=tr Strings.TabMenu.numberShortcut; image=None; flags=checkedFlag numberEnabled
                                      click=fun() -> NumberShortcutRules.setEnabled processPath (not numberEnabled) })
        let grouping = state.autoGroup
        let groupTabsItem =
            CmiRegular({
                text = tr Strings.TabMenu.autoGroupWindows
                image = None
                click = fun() -> Services.program.setAutoGroupingEnabled processPath (not grouping.selected)
                flags = (checkedFlag grouping.selected).appendList(grayed (not grouping.editable))
            })
                 
        let closeTabItem = 
            CmiRegular({
                // Under Close, so named in full as the shortcut's setting is.
                text = if multiple then tr Strings.TabMenu.closeSelected else withShortcut state.closeTabKey Strings.Settings.closeTab.caption
                image = None
                click = fun() -> if multiple then this.closeTogether(List2(live())) else this.onCloseWindow hwnd
                flags = if multiple && pinned then List2([MenuFlags.MF_GRAYED]) else List2()
            })

        // Bulk closes are scoped to the visible tabs the menu was opened on. A newly
        // arriving window or a folded neighbour was never offered for selection.
        let others = visible |> List.filter(fun tab -> not (List.contains tab selected))
        let after = TabOrder.after visible (if multiple then List.last selected else hwnd)
        let closeUnselected targets =
            if not (live()).IsEmpty then this.closeTogether(List2(targets |> List.filter group.windows.contains))
        let protectedTabs = List.forall PinnedTabs.contains
        let closeOtherTabsItem =
            CmiRegular({
                text = tr Strings.TabMenu.closeOthers
                image = None
                click = fun() -> closeUnselected others
                flags = grayed(protectedTabs others)
            })

        // Named for where the tabs are: to the right in a row, below in a column; greyed for the last tab.
        let closeTabsAfterItem =
            CmiRegular({
                text = tr (if this.ts.isVertical then Strings.TabMenu.closeBelow else Strings.TabMenu.closeToRight)
                image = None
                click = fun() -> closeUnselected after
                flags = grayed(protectedTabs after)
            })

        // With every tab from the same program, closing its windows is just "Close all".
        let mixesApps = group.windows.items.any(fun other -> os.windowFromHwnd(other).pid.exeName <> exeName)
        let closeAllExeTabsItem =
            CmiRegular({
                text = tr (Strings.TabMenu.closeAllOf exeName)
                image = None
                click = fun() -> this.onCloseAllExeWindows exeName
                flags = List2()
            })

        let closeAllTabsItem =
            CmiRegular({
                text = tr Strings.TabMenu.closeAll
                image = None
                click = fun() -> this.onCloseAllWindows()
                flags = List2()
            })

        // One Close entry, its ways of closing under it: the tab, the others, the ones after it,
        // the app's (in a group of several apps) and all.
        let closeMenu =
            CmiPopUp({text=tr Strings.TabMenu.close;image=None
                      items=List2([ Some closeOtherTabsItem; Some closeTabsAfterItem
                                    (if mixesApps then Some closeAllExeTabsItem else None); Some closeAllTabsItem ] |> List.choose id)})

        let managerItem =
            CmiRegular({
                text = tr Strings.TabMenu.settings
                image = None
                click = fun() -> Services.managerView.show()
                flags = List2()
            })

        // Borrow both icons from the strip. Before a first choice, a star stands in for the custom icon.
        let layoutItems (sources:ResizeArray<Img>) =
            let current = common (Services.program.getTabIconLayout >> Some)
            let displayed = (this.ts.tabInfo(Tab hwnd)).iconSmall
            let source = TabIconImage.original displayed
            use sample = if source.IsSome then null else GroupIconFile.load "builtin:star" |> Option.toObj
            let palette = SettingsColors.current()
            let custom = if source.IsSome then TabIconImage.onBackground displayed palette.surface elif isNull sample then SystemIcons.Information else sample
            let original = defaultArg source displayed
            let ink = GroupIconFile.glyphColor custom palette.surface palette.text
            let side = Dpi.scale 16
            let height = side + TabIconImage.projection side
            [ for layout,label in SettingsCatalog.tabIconLayouts do
                let image = Img(Sz(height,height))
                sources.Add image
                use g = image.graphics
                let inset = if layout=TabIconLayout.CustomOnly then (height-side)/2 else 0
                TabIconImage.drawLayout g custom original layout (Rectangle(0,inset,side,side)) ink
                Some(CmiRegular {text=tr label;image=Some image;flags=(checkedFlag (current=Some layout)).append(MenuItemFlags.inlineImage)
                                 click=fun () -> group.run(SetTabIconLayouts(selected,layout))}) ]

        let makeIconMenu title restore getCurrentIcon apply applyEmoji tabs =
            let staysOpen = List2([MenuItemFlags.staysOpen])
            CmiDeferred(tr title,fun sources ->
                let currentIcon = getCurrentIcon()
                let iconItem (sources:ResizeArray<Img>) (path,label) =
                    let background = (SettingsColors.current()).surface
                    let image = GroupIconFile.loadOn background path |> Option.map(fun icon ->
                        use icon = icon
                        let image = Img(GroupIconFile.menuBitmapOn (Dpi.scale 16) icon path background)
                        sources.Add(image)
                        image)
                    let flags = if currentIcon=Some path then staysOpen.append(MenuFlags.MF_DEFAULT) else staysOpen
                    CmiRegular({text=label;image=image;flags=flags
                                click=fun() -> apply (Some path)})
                let iconSection label choices =
                    Some(CmiDeferred(tr label,fun sources ->
                        match choices() with
                        | [] -> [CmiRegular {text=tr Strings.TabMenu.noIconChoices;image=None;flags=grayed true;click=ignore}]
                        | available -> List.map (iconItem sources) available))
                [
                    iconSection Strings.TabMenu.systemTabIcons (fun () -> TabIconChoices.windows |> List.map(fun (path,label) -> path,tr label))
                    iconSection Strings.TabMenu.appTabIcons TabIconChoices.applications
                    iconSection Strings.TabMenu.recentTabIcons (fun () -> GroupIconFile.recentItems Services.settings.root)
                    Some CmiSeparator
                    Some(CmiRegular {text=tr Strings.TabMenu.websiteIcons;image=None;flags=List2();click=fun () ->
                        TabIconPicker.chooseWebsite (fun path -> if group.windows.contains hwnd then apply path)})
                    Some(CmiRegular {text=tr Strings.TabMenu.chooseEmoji;image=None;flags=List2();click=fun () ->
                        TabIconPicker.chooseEmoji {new IWin32Window with member _.Handle=group.hwnd}
                            applyEmoji tabs})
                    Some(CmiRegular({text=tr Strings.TabMenu.chooseTabIconFile;image=None;flags=staysOpen;click=fun() ->
                        TabIconPicker.chooseFor title {new IWin32Window with member _.Handle=group.hwnd} apply}))
                    if Option.isSome tabs then
                        Some CmiSeparator
                        yield! layoutItems sources
                        Some CmiSeparator
                    Some(CmiRegular({text=tr restore;image=None;flags=staysOpen;click=fun() -> apply None}))
                    ] |> List.choose id)

        let iconMenu =
            let mutable switched = false
            let order = group.zorder
            let targetTabs =
                { new ICellOutput<List2<IntPtr>> with
                    member _.value =
                        if multiple then List2(live())
                        elif switched || not(group.windows.contains hwnd) then order.value
                        else List2(hwnd :: (order.value.list |> List.filter ((<>) hwnd)))
                    member _.changed =
                        { new IEvent<Handler<unit>,unit> with
                            member _.AddHandler h = order.changed.AddHandler h
                            member _.RemoveHandler h = order.changed.RemoveHandler h
                            member _.Subscribe obs =
                                switched <- false
                                order.changed.Subscribe({ new IObserver<unit> with
                                    member _.OnNext(_:unit) = switched <- true; obs.OnNext()
                                    member _.OnError err = obs.OnError err
                                    member _.OnCompleted() = obs.OnCompleted() }) } }
            let setIcons path = group.setTabIcons(selected,path)
            makeIconMenu Strings.TabMenu.tabIcon Strings.TabMenu.restoreTabIcon
                (fun () -> common Services.program.getTabIcon) setIcons
                (fun path ->
                    if multiple then setIcons path
                    else group.run(if switched then SetActiveTabIcon path else SetTabIcon(hwnd,path)))
                (Some targetTabs)

        let taskbarIconMenu =
            if not group.isSuperBarEnabled then None
            // A lone window keeps its own taskbar button even when combining is on.
            elif group.windows.count<2 then
                Some(CmiRegular {text=tr Strings.TabMenu.taskbarIcon;image=None;flags=grayed true;click=ignore})
            else
                Some(makeIconMenu Strings.TabMenu.taskbarIcon Strings.TabMenu.restoreTaskbarIcon (fun () -> Services.program.groupIcon hwnd)
                        (fun path -> Services.program.setGroupIcon(hwnd,path))
                        (fun path -> if group.windows.contains hwnd then Services.program.setGroupIcon(hwnd,path)) None)

        let stackMenu = CmiDeferred(tr Strings.TabMenu.stack,fun _ -> this.stackItems(hwnd,selected))
        let tagMenus =
            Services.tryGet<IWindowTags>() |> Option.map(fun service ->
                let item label action =
                    CmiRegular {text=tr label; image=None; flags=List2(); click=fun () -> service.Run action}
                let tags = CmiDeferred(tr Strings.Tags.titleMenu,fun images ->
                    let rows = TagMenu.membership service images (fun () -> live() |> List.filter group.windows.contains)
                    [ yield! rows
                      yield CmiSeparator
                      yield item Strings.Tags.search.caption (BrowseTags None)
                      yield item Strings.Tags.manage.caption (ManageTags hwnd)
                      yield TagMenu.scopeMenu service ])
                [ if background then yield item Strings.Tags.search.caption (BrowseTags None)
                  else yield tags
                  yield TagMenu.focus service hwnd ]) |> Option.defaultValue []
        if multiple then
            List2([
                yield CmiSection(String.Format(tr Strings.TabMenu.selectedTabs,selected.Length))
                if selected |> List.exists group.isRenamed then yield restoreTabNameItem
                yield colorMenu
                yield iconMenu
                yield CmiSeparator
                yield stackMenu
                yield! tagMenus
                yield CmiSeparator
                yield moveMenu
                yield pinTabItem
                yield CmiSeparator
                yield closeTabItem
                yield closeOtherTabsItem
                yield closeTabsAfterItem
            ])
        else
        List2([
            yield Some newTabItem
            if not background then
                yield Some renameTabItem
                if group.isRenamed(hwnd) then yield Some restoreTabNameItem
                yield Some colorMenu
                yield Some iconMenu
            if not background || not tagMenus.IsEmpty then yield Some CmiSeparator
            if not background then
                yield Some splitMenu
                // Read the group's current stack choices when the submenu opens.
                yield Some stackMenu
            yield! List.map Some tagMenus
            yield Some CmiSeparator
            yield Some positionItem
            yield Some alignmentItem
            yield Some autoHideItem
            yield Some iconOnlyItem
            yield Some CmiSeparator
            if not background then yield Some moveMenu
            yield Some(CmiRegular {text=tr Strings.GroupTemplates.saveFromGroup;image=None;flags=List2()
                                   click=fun () -> Services.program.saveGroupTemplate hwnd})
            if not background then yield Some pinTabItem
            yield Some(CmiRegular({ text=tr Strings.TabMenu.groupTopmost; image=None; flags=checkedFlag group.alwaysOnTop
                                    click=fun () -> group.run ToggleGroupTopmost }))
            yield Some borderMenu
            yield Some windowBehaviorMenu
            yield Some CmiSeparator
            yield Some sortTabsItem
            yield Some combineIconsInTaskbar
            yield combineBlockedItem
            yield taskbarIconMenu
            if not background then
                yield Some CmiSeparator
                yield Some closeTabItem
                yield Some closeMenu
                yield Some(CmiSection(pid.appName))
                yield Some enableTabsItem
                yield Some groupTabsItem
                yield Some shortcutsItem
                yield Some numberItem
            yield Some CmiSeparator
            yield Some managerItem
        ]).choose(id)

    member private this.initAutoHide() =
        let hideTimer = new Timer()
        let isMaximized = Cell.import(group.isMaximized)
        let isMoving = Cell.import(group.isMoving)
        let isShownInside = Cell.import(this.ts.isShownInside)
        let isMouseOver = Cell.import(group.isMouseOver)
        let propCell(key,def) =
            let cell = Cell.create(group.bb.read(key, def))
            let update() = cell.value <- group.bb.read(key, def)
            group.bb.subscribe key update
            cell

        // "Never", "Maximized" or "Always"; a choice made in this group's tab menu beats the global default.
        let autoHideCell = Cell.create(group.bb.read("autoHideMode", autoHideDefault))
        let updateAutoHide() = autoHideCell.value <- group.bb.read("autoHideMode", autoHideDefault)
        group.bb.subscribe "autoHideMode" updateAutoHide
        let mutable disposed = false
        let autoHideSubscription = Services.settings.notifyValue "autoHideMode" (fun value ->
            let mode = value.cast<string>()
            group.invokeAsync(fun () ->
                if not disposed then
                    autoHideDefault <- mode
                    updateAutoHide()))
        let windowCount = Cell.create(group.windows.count)
        let updateCount _ = windowCount.value <- group.windows.count
        group.added.Add(updateCount)
        group.removed.Add(updateCount)
        let watchChoice key =
            let cell = Cell.create(Services.settings.getValue(key).cast<string>())
            let subscription = Services.settings.notifyValue key (fun value ->
                group.invokeAsync(fun () -> if not disposed then cell.value <- value.cast<string>()))
            group.exited.Add(fun _ -> subscription.Dispose())
            cell
        let singleMode = watchChoice "singleTabMode"
        let hideStyle = watchChoice "autoHideStyle"
        Cell.listen(fun () ->
            let hide = autoHideCell.value<>"Never" || (singleMode.value<>"Follow" && windowCount.value<=1)
            if hide<>hideWhenMaximized then
                hideWhenMaximized <- hide
                if unified && group.isMaximized.value && this.ts.dock=TabDockTop then this.updateTsPlacement())
        let titleBarHover = propCell("titleBarHover",false)
        let showOnSwitchCell = Cell.create(Services.settings.getValue("showTabsOnSwitch").cast<bool>())
        let showOnSwitchSubscription = Services.settings.notifyValue "showTabsOnSwitch" (fun value ->
            let enabled = value.cast<bool>()
            group.invokeAsync(fun () -> if not disposed then showOnSwitchCell.value <- enabled))
        group.exited.Add(fun _ ->
            disposed <- true
            autoHideSubscription.Dispose()
            showOnSwitchSubscription.Dispose()
            hideTimer.Dispose())
        let contextMenuVisibleCell = propCell("contextMenuVisible", false)
        let numberBadgeKeysCell = propCell("numberBadgeKeys", (SettingsCatalog.textDefault "numberLeaderKeys",""))
        Cell.listen(fun() -> this.ts.numberBadgeKeys <- numberBadgeKeysCell.value)
        let numberBadgesCell = propCell("numberBadges", false)
        Cell.listen(fun() -> this.ts.numberBadges <- numberBadgesCell.value)
        let renamingTabCell = propCell("renamingTab", false)
        let isRecentlySwitchedCell =
            let cell = Cell.create(false)
            let cbRef = ref None
            let mutable previousForeground = group.foreground
            group.exited.Add(fun _ ->
                cbRef.Value.iter(fun (pending:IDisposable) -> pending.Dispose())
                cbRef := None)
            group.foregroundChanged.Add <| fun() ->
                cbRef.Value.iter <| fun(d:IDisposable) -> d.Dispose()
                cbRef := None
                let foreground = group.foreground
                let switched = previousForeground <> foreground &&
                               group.windows.contains(previousForeground) && group.windows.contains(foreground)
                previousForeground <- foreground
                cell.value <- switched
                if switched then
                    cbRef := Some(ThreadHelper.cancelablePostBack 1000 <| fun() -> cell.value <- false)
            cell
        let mutable checkMargin = false
        let mutable inMargin = false
        let mutable hideDelay = 0
        let armHide near =
            inMargin <- near
            hideTimer.Interval <- if near then 80 else hideDelay
            hideTimer.Start()
        hideTimer.Tick.Add(fun _ ->
            if not disposed then
                let near = checkMargin && this.ts.pointerNearTabs
                if near<>inMargin then armHide near
                elif not near then
                    hideTimer.Stop()
                    checkMargin <- false
                    this.ts.isShrunk <- true)
        Cell.listen <| fun() ->
            // Start collapsed before the first window paints, so a new tab never flashes up.
            let hideAlone = singleMode.value<>"Follow" && windowCount.value<=1
            let autoHide =
                hideAlone || autoHideCell.value = "Always" ||
                ((isMaximized.value || isShownInside.value) && autoHideCell.value = "Maximized")
            let full = autoHide && (if hideAlone then singleMode.value else hideStyle.value)="Full"
            this.ts.hideCollapsedBar <- full
            let revealOnTitle = full && windowCount.value>1 && titleBarHover.value
            let hovering = autoHide && (revealOnTitle || isMouseOver.value)
            // A second leave notification or the end of a switch preview can
            // re-evaluate this listener while the pointer is still in the margin.
            checkMargin <- autoHide && isMaximized.value && windowCount.value>0 && (hovering || checkMargin)
            let shrink =
                autoHide && not hovering &&
                isDraggingCell.value.not &&
                titleBarDragCell.value.not &&
                (isMoving.value.not || (not full && (Services.settings.getValue("titleBarDrop") :?> string)="Off")) &&
                contextMenuVisibleCell.value.not &&
                numberBadgesCell.value.not &&
                renamingTabCell.value.not &&
                (showOnSwitchCell.value.not || isRecentlySwitchedCell.value.not)
            if not shrink then
                hideTimer.Stop()
                this.ts.pointerRevealed <- hovering || checkMargin
                this.ts.isShrunk <- false
            elif windowCount.value=0 then
                hideTimer.Stop()
                this.ts.isShrunk <- true
            elif not (checkMargin && hideTimer.Enabled) then
                hideTimer.Stop()
                // Give the pointer time to reach the tab without restarting the grace period on leave.
                let delay =
                    match group.timeSinceMove with
                    | Some ms when full && ms<500L -> max 100 (500-int ms)
                    | _ when full -> 200
                    | _ -> 100
                hideDelay <- if checkMargin then max 350 delay else delay
                armHide (checkMargin && this.ts.pointerNearTabs)

    member private this.beginTabDrag(info:TabDragInfo,ptScreen,selected:Tab list,handle,clicked,?fromList:bool) =
        let tab = info.tab
        let fromList = defaultArg fromList false
        let reorder = if handle || fromList || selected.Length>1 then None else this.ts.stackReorder(tab,ptScreen)
        let memberDrag =
            if fromList || reorder.IsSome then
                let pad = Dpi.scale 8
                // A stack can fill the entire visible row. Keep its transparent ends available
                // for dropping beside it, with the same reach as the strip's normal hit test.
                let dx,dy =
                    if this.ts.isVertical then pad,Dpi.scale DragRouting.stripMargin
                    else Dpi.scale DragRouting.stripReach,pad
                Some {sourceBounds=this.ts.visibleTabBounds.inflate(dx,dy);reorder=reorder;joinAt=this.ts.stackJoinAt tab}
            else None
        let tabs,stacks = if memberDrag.IsSome then [tab],[] else this.ts.dragMembers selected
        let data =
            if tabs.Length=1 && memberDrag.IsNone then box info else
            box {split=None; frame=None; source=this.ts.hwnd; grabbed=info; stacks=stacks; memberDrag=memberDrag
                 members=tabs |> List.map(fun (Tab h) -> h)
                 infos=tabs |> List.map(fun t -> t,this.ts.tabInfo t)}
        let offset,draw = this.ts.dragTabs(tabs,tab,separate=memberDrag.IsSome)
        let grip = info.offsetIn((this.ts.rowTab tab).size)
        Services.dragDrop.beginDrag(this.ts.hwnd,draw,grip.add(offset),ptScreen,data,clicked)

    interface ITabStripMonitor with
        member x.tabClick((btn, tab, part, action, pt, keys)) =
            let (Tab(hwnd)) = tab
            let ptScreen = this.ts.toScreen(pt)
            // A seam carries the whole split without activating either pane.
            if part.isAddButton then
                if action=MouseUp then
                    match btn with
                    | MouseLeft -> Services.program.newTab hwnd
                    | MouseRight -> this.pickExistingWindow()
                    | _ -> ()
            elif part=TabSplit then
                if action=MouseDown then
                    let layout = group.layoutFor hwnd
                    let members = SplitView.paneOrder layout
                    let menu() = this.showSplitMenu(ptScreen,Some hwnd)
                    if btn=MouseRight then menu()
                    elif btn=MouseLeft && members.Length>1 then
                        let grip = pt.sub(this.ts.tabLocation tab)
                        let _,sprite = this.ts.tabSprites.pick(fun (location,sprite) -> if sprite.id=tab then Some(location,sprite) else None)
                        let info = { sourceInFront=group.windows.contains(os.foreground.hwnd); tab=tab; tabOffset=grip; tabSize=sprite.size
                                     layout=group.tabLayout }
                        let batch = {source=this.ts.hwnd; members=members; grabbed=info; split=SplitView.layoutOf layout; frame=Some group.layoutFrame; stacks=[]; memberDrag=None
                                     infos=members |> List.map(fun h -> Tab h,this.ts.tabInfo(Tab h))}
                        let offset,draw = this.ts.dragTabs(List.map Tab members,tab)
                        Services.dragDrop.beginDrag(this.ts.hwnd,draw,grip.add(offset),ptScreen,box batch,fun () -> this.invokeAsync menu)
            else
            mouseEvent.Trigger(hwnd, btn, action, pt)
            match action with
            | MouseDown ->
                group.flashTab(tab, false)
                match btn with
                | MouseRight ->
                    os.windowFromHwnd(group.topWindow).setForeground(false)
                // Closing one member should not bring the whole stack to the foreground.
                | MouseLeft when part=TabClose && this.ts.hasStacks -> ()
                | MouseLeft ->
                    let pressed = this.ts.rowTab tab
                    let modified = keys.HasFlag Keys.Shift || keys.HasFlag Keys.Control
                    let completeClick = selection.beginPress(group.navigationOrder,hwnd,keys.HasFlag Keys.Shift,keys.HasFlag Keys.Control,group.topWindow)
                    let members = selection.items group.lorder.list
                    this.ts.markTabs(List.map Tab members)
                    dragPartner <- group.topWindow
                    dragSource <- Some hwnd
                    dragStartIndex <- group.lorder.list |> List.tryFindIndex ((=) hwnd)
                    // A press in a covered group must not raise it over the destination.
                    let inFront = group.windows.contains(os.foreground.hwnd)
                    dragParked <-
                        match group.layoutFor hwnd,group.layout with
                        | GroupLayout.Single,Split panes when inFront && not modified -> Some panes
                        | _ -> None
                    if part = TabClose || (inFront && not modified) then group.tabActivate(tab, false)
                    if part <> TabClose && (not modified || selection.contains hwnd) then
                        let selected = if members.IsEmpty then [tab] else List.map Tab members
                        let dragOffset = ptScreen.sub(pressed.location)
                        let info = { sourceInFront=inFront; tab=tab; tabOffset=dragOffset; tabSize=pressed.size; layout=group.tabLayout }
                        let clicked() =
                            if modified then this.invokeSync(fun () ->
                                completeClick()
                                this.ts.markTabs(selection.items group.lorder.list |> List.map Tab))
                            else this.invokeSync(fun () ->
                                selection.single hwnd
                                this.ts.markTabs []
                                if not inFront && group.windows.contains hwnd then group.tabActivate(tab,false))
                        this.beginTabDrag(info,ptScreen,selected,false,clicked)
                | MouseMiddle ->
                    if not (this.ts.hasStacks && (Services.settings.getValue("enableMiddleClickClose") :?> bool)) then
                        group.tabActivate(tab, false)
            | _ -> ()
    
        member x.tabActivate((tab)) = 
            group.tabActivate(tab, false)
            
        member x.tabMoved(Tab(hwnd), index) =
            group.onTabMoved(hwnd, index)

        member x.tabClose(Tab(hwnd)) =
            os.windowFromHwnd(hwnd).close()

        member x.windowMsg(msg) = 
            ()
            
    /// What a drag at this point meets, on this thread: the strip's row first; else what a drop
    /// would do (an empty pane, or one at an empty pane's edge, is filled; anything else
    /// splits). A split's place shows once `rest` of its zone reaches 1, growing out of its edge,
    /// with nothing before; an empty pane's at once.
    member private this.probeLayout(data:obj,pt:Pt,rest:LayoutDrop -> float) =
        match this.nearTabs pt with
        | Some strip -> NearStrip strip
        | None ->
            let proposal = this.layoutProposal(data,pt)
            let aim =
                match proposal with
                | None -> NoAim
                | Some(FillEmpty _,_) -> FillAim
                | Some(SplitAt(path,_,_),_) ->
                    match group.splitLayout |> Option.bind(SplitView.pane path) with
                    | Some Empty -> FillAim
                    | _ -> SplitAim
            let zone = if aim=SplitAim then proposal |> Option.map fst else None
            let progress = zone |> Option.map rest |> Option.defaultValue 0.0
            let shown =
                if aim=FillAim || (aim=SplitAim && progress>=1.0) then
                    layoutDrop <- proposal |> Option.map fst
                    this.showProposal proposal
                else
                    if aim=SplitAim then
                        layoutDrop <- None
                        layoutPreview |> Option.iter(fun window -> window.fadeOut())
                    false
            Aimed(aim,zone,shown)

    member private this.layoutProposal(data:obj,pt:Pt) =
        let drag = unbox<TabDragInfo> data
        let (Tab hwnd) = drag.tab
        // A tab of this group, still in it or taken out by this drag, may split the group; a tab
        // from elsewhere may too, or fill an empty pane, if it is on the same desktop.
        let own = dragSource=Some hwnd || group.windows.contains hwnd
        let gap = Dpi.scale SplitMetrics.gap
        // Only refused when both desktops are known and differ; a window hidden for the drag may report none.
        let sameDesktop() =
            own ||
            (match VirtualDesktop.groupingDesktopId hwnd,VirtualDesktop.groupingDesktopId group.topWindow with
             | Some a,Some b -> a=b
             | _ -> true)
        // At the group's own edge the whole group splits; further in, the pane under the pointer.
        // Panes parked behind the tab shown are out of sight and not aimed at: the drop goes
        // beside the window shown. (Panes parked by the drag's own tab came back as it left
        // the strip.)
        let edge() =
            group.bounds.value |> Option.bind(fun bounds ->
                // Windows can hit the invisible resize border just beyond the DWM frame.
                let point =
                    if bounds.containsPoint pt || bounds.isEmpty then pt
                    else
                        let panes =
                            match group.splitLayout with
                            | Some s -> SplitView.windows s
                            | None -> [group.topWindow]
                        if panes |> List.exists(fun pane -> (os.windowFromHwnd pane).bounds.containsPoint pt) then
                            Pt(max bounds.left (min (bounds.right-1) pt.x),max bounds.top (min (bounds.bottom-1) pt.y))
                        else pt
                SplitGeometry.dropAt point (Dpi.scale SplitMetrics.edgeZone) (Dpi.scale SplitMetrics.outerZone) gap bounds group.splitLayout
                |> Option.map(fun ((path,axis,side),rect) -> SplitAt(path,axis,side),rect))
        if not(WinUserApi.IsWindow hwnd) then None
        else
            match group.emptyPaneAt(pt) with
            | Some(path,bounds) -> if sameDesktop() then Some(FillEmpty path,bounds) else None
            | None when group.windows.count>0 && sameDesktop() -> edge()
            | None -> None

    member private this.showProposal(proposal:(LayoutDrop * Rect) option) =
        match proposal with
        | Some(drop,bounds) ->
            if layoutPreview.IsNone then layoutPreview <- Some(new LayoutPreview())
            // A split grows out of the edge it takes; an empty pane fades in where it is.
            let from =
                match drop with
                | SplitAt(_,axis,side) -> Some((PreviewGrow.start bounds axis side).Rectangle)
                | FillEmpty _ -> None
            layoutPreview.Value.showAt(bounds.Rectangle,from,{new IWin32Window with member _.Handle=this.ts.hwnd})
            true
        | None ->
            layoutPreview |> Option.iter(fun window -> window.fadeOut())
            false

    member private this.resetLayoutDrop() =
        layoutDrop <- None
        layoutPreview |> Option.iter(fun window -> window.fadeOut())

    /// The strip, when the point lies within `DragRouting.stripMargin` of its tabs in sight, or
    /// `DragRouting.stripReach` along a row, and only there: running the group's whole
    /// width, or a column's whole height, the strip took in a tab carried anywhere over the
    /// window's title bar or along its side. The rest of the window's edge offers a split, once
    /// the pointer rests there.
    member private this.screenTabBounds() =
        this.ts.tabSprites.list |> List.map(fun (point,sprite) -> sprite.id,Rect(this.ts.toScreen point,sprite.size)) |> Map.ofList

    member private this.nearBounds(pt:Pt,rects:Rect list) =
        if not rects.IsEmpty && this.ts.visible && WinUserApi.IsWindowVisible this.ts.hwnd then
            let margin,reach = Dpi.scale DragRouting.stripMargin,Dpi.scale DragRouting.stripReach
            // Along a row only: down a column, past its last tab is where a tab is dragged out.
            let dx,dy = if this.ts.isVertical then margin,margin else reach,margin
            let left,right = (rects |> List.map(fun r -> r.left) |> List.min)-dx,(rects |> List.map(fun r -> r.right) |> List.max)+dx
            let top,bottom = (rects |> List.map(fun r -> r.top) |> List.min)-dy,(rects |> List.map(fun r -> r.bottom) |> List.max)+dy
            if pt.x>=left && pt.x<right && pt.y>=top && pt.y<bottom then Some this.ts.hwnd else None
        else None

    member private this.nearTabs(pt:Pt) =
        this.nearBounds(pt,this.ts.rowTabs)

    interface IBatchSlot with
        member this.endBatch(localOrder,change) =
            if WinUserApi.IsWindow this.ts.hwnd then this.invokeSync(fun () ->
                this.ts.withUpdate(fun () ->
                    // A stack can disappear during capture. Never reorder on a failed join.
                    if change |> Option.forall this.ts.editStack then
                        localOrder |> Option.iter(fun order -> group.run(SetTabOrder order))
                    this.ts.maskBatch([],false)
                    selection.clear()
                    this.ts.markTabs []))
        member this.mask(hidden,covered) =
            if WinUserApi.IsWindow this.ts.hwnd then this.invokeSync(fun () -> this.ts.maskBatch(hidden,covered))
        member this.slot(pt,members,preview) =
            if not(WinUserApi.IsWindow this.ts.hwnd) then None
            else this.invokeSync(fun () ->
                let bounds = preview |> Option.map(fun frame -> frame.painted) |> Option.defaultWith this.screenTabBounds
                if this.nearBounds(pt,bounds |> Map.toList |> List.map snd).IsNone then None else
                let original = group.lorder.list
                let leaving =
                    match members with
                    | [h] -> this.ts.stackGroups |> List.tryFind(List.contains (Tab h))
                    | _ -> None
                let rest =
                    match leaving with
                    | Some tabs -> TabStacks.withoutMember (Tab members.Head) tabs original
                    | None -> original |> List.filter(fun h -> not(List.contains h members))
                // Hit each neighbouring stack once, at the middle of its painted extent.
                // Its first window sets its place, even when another window shows the count.
                let stacks =
                    match leaving with
                    | None -> this.ts.stackGroups
                    | Some tabs ->
                        let dragged = Tab members.Head
                        let view = this.ts.remainingStackLayout(dragged,List2(List.map Tab rest))
                        let groups = view.groups |> List.map snd
                        // A lone survivor still needs the folded representative's old hit box.
                        match tabs |> List.filter ((<>) dragged) with
                        | [last] when (view.group last).IsNone -> [last]::groups
                        | _ -> groups
                let tails = stacks |> List.collect List.tail |> Set.ofList
                let stops order = if tails.IsEmpty then order else order |> List.filter(fun h -> not (tails.Contains(Tab h)))
                let grouped (rects:Map<Tab,Rect>) =
                    (rects,stacks) ||> List.fold(fun result stack ->
                        match stack |> List.choose rects.TryFind with
                        | [] when leaving.IsSome && List.contains stack.Head leaving.Value ->
                            // Pulling out the representative leaves its folded slot to the remaining members.
                            match rects.TryFind(Tab members.Head) with
                            | Some r -> result.Add(stack.Head,r)
                            | None -> result
                        | [] -> result
                        | first::others -> result.Add(stack.Head,List.fold (fun (r:Rect) other -> r.union other) first others))
                let bounds = grouped bounds
                let preview = preview |> Option.map(fun frame -> {frame with next=grouped frame.next})
                let vertical = this.ts.isVertical
                let midpoint (r:Rect) = if vertical then r.top+r.height/2 else r.left+r.width/2
                let insert (windows:IntPtr list) (members:IntPtr list) =
                  if members.IsEmpty then windows else
                  let rest = stops windows
                  let index =
                    match preview with
                    | Some frame when List.filter(fun h -> List.contains h rest) frame.order=rest &&
                                      rest |> List.forall(fun h -> bounds.ContainsKey(Tab h) && frame.next.ContainsKey(Tab h)) ->
                        let before = frame.order |> List.takeWhile(fun h -> not(List.contains h members)) |> List.filter(fun h -> List.contains h rest) |> List.length
                        let motion = if vertical then frame.motion.y else frame.motion.x
                        let carried = members |> List.choose(fun h -> frame.next.TryFind(Tab h))
                        // Wait for the sliding neighbour's settled midpoint on a reversal.
                        if carried.IsEmpty then before
                        elif motion>0 then
                            let edge = carried |> List.map(fun r -> if vertical then r.bottom else r.right) |> List.max
                            let crossed = rest |> List.skip before |> List.takeWhile(fun h ->
                                edge >= max (midpoint bounds.[Tab h]) (midpoint frame.next.[Tab h]))
                            before+crossed.Length
                        elif motion<0 then
                            let edge = carried |> List.map(fun r -> if vertical then r.top else r.left) |> List.min
                            let crossed = rest |> List.take before |> List.rev |> List.takeWhile(fun h ->
                                edge <= min (midpoint bounds.[Tab h]) (midpoint frame.next.[Tab h]))
                            before-crossed.Length
                        else before
                    | _ ->
                        let pointer = if vertical then pt.y else pt.x
                        rest |> List.takeWhile(fun h -> bounds.TryFind(Tab h) |> Option.forall(fun r -> pointer>=midpoint r)) |> List.length
                  // A neighbouring split moves past the pointer as a single block.
                  let index =
                    if index=0 || index=rest.Length then index else
                    let panes = group.layoutFor rest.[index] |> SplitView.paneOrder
                    if not(List.contains rest.[index-1] panes) then index else
                    let inside h = List.contains h panes
                    let left = rest |> List.take index |> List.rev |> List.takeWhile inside |> List.length
                    let right = rest |> List.skip index |> List.takeWhile inside |> List.length
                    match bounds.TryFind(Tab rest.[index-1]),bounds.TryFind(Tab rest.[index]) with
                    | Some prevRect,Some nextRect ->
                        let pointer = if vertical then pt.y else pt.x
                        let boundary = (midpoint prevRect + midpoint nextRect)/2
                        if left<right || (left=right && pointer<boundary) then index-left else index+right
                    | _ -> index
                  let at =
                    if index=rest.Length then windows.Length
                    else windows |> List.findIndex ((=) rest.[index])
                  List.take at windows @ members @ List.skip at windows
                let pinned,ordinary = List.partition PinnedTabs.contains rest
                let pinnedBatch,ordinaryBatch = List.partition PinnedTabs.contains members
                let order = insert pinned pinnedBatch @ insert ordinary ordinaryBatch
                Some(this.ts.hwnd,if leaving.IsNone && not tails.IsEmpty && stops order=stops original then original else order))

        member this.picture(batch,order,change) = this.invokeSync(fun () ->
            let insideStack = batch.memberDrag.IsSome && change.IsNone
            let joining = match change with Some(AddToStack _) -> true | _ -> false
            let sprite = this.ts.carriedRowSprite(batch.infos,List.map Tab order,batch.grabbed.tab,true,stacks=batch.stacks,?change=change)
            let origin = this.ts.toScreen Pt.empty
            let vertical = sprite.isVertical
            let axis (p:Pt) = if vertical then p.y else p.x
            let members = batch.members |> List.map Tab |> Set.ofList
            let positions = sprite.lorder.list |> List.map(fun tab -> tab,sprite.tabLocation tab) |> Map.ofList
            let sizes = positions |> Map.map(fun tab _ -> (sprite.tabBounds tab).Size.Sz)
            let grabbed = sprite.tabBounds batch.grabbed.tab
            let grip = grabbed.Location.Pt.add(batch.grabbed.offsetIn grabbed.Size.Sz)
            let span tabs =
                let bounds = tabs |> Seq.filter sprite.tabs.contains |> Seq.map sprite.tabBounds |> Seq.reduce(fun a b -> Rectangle.Union(a,b))
                if vertical then bounds.Top,bounds.Bottom else bounds.Left,bounds.Right
            let first,last = span members
            let start,finish =
                match batch.reorder with
                | Some within when insideStack -> span within.slots
                | _ -> 0,(if vertical then sprite.tabAreaHeight else sprite.tabAreaWidth)
            { location=origin.add(sprite.renderBounds.Location.Pt)
              screenBounds=Map.map(fun tab point -> Rect(origin.add point,sizes.[tab]))
              positions=fun pointer ->
                // Snap to the destination slot so the final order and both counts are visible.
                if joining then positions else
                let delta = between (start-first,max (start-first) (finish-last)) (axis (pointer.sub origin)-axis grip)
                let offset = if vertical then Pt(0,delta) else Pt(delta,0)
                positions |> Map.map(fun tab point -> if members.Contains tab then point.add offset else point)
              draw=fun points -> this.invokeSync(fun () ->
                let position tab pt = points |> Map.tryFind tab |> Option.defaultValue pt
                sprite.renderAt(position,sortingStack=(insideStack || joining))) })

    interface ITitleBarDropTarget with
        member this.titleBarDrag(starting,report) =
            this.invokeAsync <| fun() ->
                titleBarDragCell.value <- starting
                this.ts.showDropSlots starting
                if starting && WinUserApi.IsWindow this.ts.hwnd && not group.windows.isEmpty then
                    group.bounds.value |> Option.iter(fun frame ->
                        report { strip=this.ts.hwnd
                                 tabs=this.ts.rowTabs
                                 dock=this.ts.dock
                                 pinned=group.lorder.list |> List.filter PinnedTabs.contains |> List.length
                                 frame=frame
                                 shown=group.topWindow
                                 windows=group.windows.items.list })

        member this.rowImage(brought,index,front,report) =
            this.invokeAsync <| fun() ->
                if WinUserApi.IsWindow this.ts.hwnd then
                    report(this.ts.rowImageWith(brought,index,Tab front))

        member this.coverRow(covered,ready) =
            this.invokeAsync <| fun() ->
                if WinUserApi.IsWindow this.ts.hwnd then this.ts.coverRow covered
                ready()

        member this.tabInfos(whole,hwnd,report) =
            this.invokeAsync <| fun() ->
                if WinUserApi.IsWindow this.ts.hwnd && group.windows.contains hwnd then
                    let windows = if whole then group.lorder.list else [hwnd]
                    let infos = [for window in windows -> Tab window,this.ts.tabInfo(Tab window)]
                    // The middle of the window's tab from its anchored edge, as its row stands.
                    let middle =
                        match group.bounds.value,List.tryFindIndex ((=) (Tab hwnd)) this.ts.lorder.list with
                        | Some frame,Some _ ->
                            let r = this.ts.rowTab(Tab hwnd)
                            let fromBottom = this.ts.dock=TabDockBottom
                            let centre = Pt(r.left+r.width/2,r.top+r.height/2)
                            let visible = this.ts.visibleTabBounds
                            let span =
                                if not whole || visible.isEmpty then Rect(Pt.empty,Sz(1,1))
                                elif this.ts.isVertical then Rect(Pt(0,visible.top-centre.y),Sz(1,visible.height))
                                else Rect(Pt(visible.left-centre.x,0),Sz(visible.width,1))
                            Some {middle=centre.sub(if fromBottom then frame.BL else frame.TL); fromBottom=fromBottom; span=span}
                        | _ -> None
                    report(infos,middle)

        member this.shownElsewhere(shown) =
            this.invokeAsync <| fun() ->
                if WinUserApi.IsWindow this.ts.hwnd then group.setMergePreview shown

    interface ILayoutDropTarget with
        member this.probe(data,pt,rest) =
            if not(WinUserApi.IsWindow(this.ts.hwnd)) then Aimed(NoAim,None,false)
            else this.invokeSync(fun () -> this.probeLayout(data,pt,rest))

        member this.clearPreview() =
            if WinUserApi.IsWindow(this.ts.hwnd) then this.invokeSync(fun () -> this.resetLayoutDrop())

        member this.commit(data,pt) =
            if not(WinUserApi.IsWindow(this.ts.hwnd)) then false
            else this.invokeSync(fun () ->
                let drag = unbox<TabDragInfo> data
                let (Tab hwnd) = drag.tab
                let dropped =
                    match layoutDrop with
                    | Some drop when WinUserApi.IsWindow hwnd ->
                        let own = dragSource=Some hwnd || group.windows.contains hwnd
                        // The dragged tab went on top at mouse-down, so the tab shown before is its
                        // partner; a tab from another group, or a pane's own tab that was already in
                        // front, joins the tab shown now. The first other tab of the strip was taken
                        // before: a tab behind, waiting pane-sized under a pane, whose rectangle the
                        // group then took for its frame.
                        let partner =
                            if not own then group.topWindow
                            elif dragPartner<>hwnd && group.windows.contains dragPartner then dragPartner
                            elif group.topWindow<>hwnd && group.windows.contains group.topWindow then group.topWindow
                            else group.lorder.list |> List.tryFind((<>) hwnd) |> Option.defaultValue hwnd
                        // Let go: the drop's own transition plays.
                        group.transitionsPaused <- false
                        group.dropTab(hwnd,drop,partner)
                        true
                    | _ -> false
                this.resetLayoutDrop()
                dropped)

    interface IDragDropTarget with
        member this.dragBegin() =
            this.invokeAsync <| fun() ->
                isDraggingCell.value <- true
                this.ts.transparent <- false
                group.transitionsPaused <- true
                if WinUserApi.IsWindow this.ts.hwnd then
                    if layoutPreview.IsNone then layoutPreview <- Some(new LayoutPreview())
                    layoutPreview.Value.prepare()
                
        member this.dragEnter dragInfo pt =
            this.invokeSync <| fun() -> 
                let dragInfo = dragInfo :?> TabDragInfo
                let (Tab(hwnd)) = dragInfo.tab
                dragPtCell.set(pt)
                dragInfoCell.set(Some dragInfo)
                let lone = this.ts.tabs.contains dragInfo.tab && this.ts.tabs.count=1
                if lone then this.updateTsSlide()
                else
                    this.ts.beginSlide(dragInfo.tab,fun () ->
                        this.ts.addTab dragInfo.tab
                        // The destination group owns its cached icons. Drag data
                        // can outlive the source group's membership and cache.
                        if not(group.windows.contains hwnd) then
                            group.holdForDrag hwnd
                        group.addWindow(hwnd, false)
                        joinedByDrag <- true
                        this.tabSlide)
                this.ts.dragScrollPoint <- Some pt
                not lone

        member this.dragMove(pt) =
            this.invokeSync <| fun() ->
                dragPtCell.set(pt)
                this.updateTsSlide()
                this.ts.dragScrollPoint <- Some pt

        member this.takes(pt) =
            WinUserApi.IsWindow(this.ts.hwnd) && this.invokeSync(fun () -> (this.nearTabs pt).IsSome)

        member this.dragExit() =
            this.invokeSync <| fun() ->
                this.ts.dragScrollPoint <- None
                match dragInfoCell.value with
                | Some(dragInfo) ->
                    let tab = dragInfo.tab
                    if this.ts.tabs.contains(tab) then
                        this.ts.removeDraggedTab(tab)
                        dragInfoCell.set(None)       
                        let (Tab(hwnd)) = tab
                        let window = os.windowFromHwnd(hwnd)
                        if dragStartFrame.IsNone && group.keepWindowSizes && group.layout=GroupLayout.Single && not (group.isHeldByDrag hwnd) then
                            dragStartFrame <- Some(hwnd,window.placement,IndependentWindowParking.locationBeforeDrag window)
                        group.releaseDrag(hwnd,false)
                        // The tab behind shows where it is, in the group's place in the order: chosen,
                        // it brought the group up over the one the tab was carried to.
                        let wasTop = group.topWindow=hwnd
                        let wasPane = group.layoutFor hwnd<>GroupLayout.Single
                        group.removeDraggedWindow(hwnd)
                        window.hideOffScreen(None)
                        // Losing a pane already chose its neighbour. A different parked split
                        // can now be first in the list and must stay parked.
                        if not wasPane && dragSource=Some hwnd && dragInfo.sourceInFront then
                            match group.layout,dragParked with
                            | Parked s,Some previous when s.tree=previous.tree -> group.execute FocusOther
                            | Parked _,None when wasTop ->
                                if dragPartner<>IntPtr.Zero && dragPartner<>hwnd && group.windows.contains dragPartner && group.layoutFor dragPartner=GroupLayout.Single then
                                    group.tabActivate(Tab dragPartner,false)
                                else
                                    group.showTabBefore hwnd
                                    // Without a recorded predecessor, stacking can expose any pane.
                                    // Return to the most recently parked split instead of showing one pane alone.
                                    match group.layout,group.layoutFor group.topWindow with
                                    | Parked _,Parked _ -> group.execute FocusOther
                                    | _ -> ()
                            | _ -> ()
                        dragParked <- None
                        joinedByDrag <- false
                | None -> ()
                this.updateTsSlide()

        /// The tab comes back to where the drag took it from; a tab that left is a member again.
        member this.dragCancel(data) =
            this.invokeSync <| fun() ->
                let drag = unbox<TabDragInfo> data
                let (Tab hwnd) = drag.tab
                dragInfoCell.set(None)
                this.ts.dragScrollPoint <- None
                group.releaseDrag(hwnd,true)
                if WinUserApi.IsWindow hwnd then
                    // Dragging out temporarily moves even an independent window to a screen corner.
                    match dragStartFrame with
                    | Some(source,placement,point) when source=hwnd ->
                        let window = os.windowFromHwnd hwnd
                        window.setPlacement placement
                        IndependentWindowParking.restoreAt hwnd point
                    | _ -> ()
                    if not(group.windows.contains hwnd) then group.addWindow(hwnd,false)
                    dragStartIndex |> Option.iter(fun index -> this.ts.moveTab(drag.tab,index))
                    group.tabActivate(drag.tab,false)
                joinedByDrag <- false
                this.updateTsSlide()

        member this.dragEnd() =
            this.invokeAsync <| fun() ->
                group.transitionsPaused <- false
                dragSource <- None
                dragParked <- None
                dragStartIndex <- None
                dragStartFrame <- None
                this.ts.dragScrollPoint <- None
                isDraggingCell.value <- false
                this.ts.transparent <- true
                match this.ts.movedTab with
                | Some(tab, index) ->
                    this.ts.moveTab(tab, index)
                    let (Tab moved) = tab
                    group.onTabsReordered(moved)
                | None -> ()
                if joinedByDrag && dragInfoCell.value.IsSome then group.joinedByHand()
                // Let go in this strip: the window it carried in comes into place, in front.
                dragInfoCell.value |> Option.iter(fun drag ->
                    let (Tab hwnd) = drag.tab
                    let pointer = this.ts.toScreen(dragPtCell.value)
                    group.releaseDrag(hwnd,true,landing=(fun window -> this.tabLanding(drag,pointer,window))))
                joinedByDrag <- false
                dragInfoCell.set(None)
                this.updateTsSlide()
