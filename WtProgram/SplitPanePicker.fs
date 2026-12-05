namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

module SplitPaneList =
    /// The windows in the order given, the most recently used first, as Switch windows lists
    /// them: the one to put beside the tab is most often among the first.
    let entries (windows:(IntPtr * string * string) list) =
        windows |> List.mapi(fun index (hwnd,title,program) -> { TabSearch.create hwnd title title program with recency=index })

/// The window list for a pane: the tab search's box, over the pane or the group about to split;
/// type to filter, and Enter or a click puts the window there.
type SplitPanePicker() =
    let open' (within:Rectangle) prompt windows choose =
        let entries = SplitPaneList.entries windows
        // Half the screen wide and most of its height, so most windows can be picked without
        // scrolling; the box and scope line above the rows take about two rows.
        let area = Screen.FromRectangle(within).WorkingArea
        let rows = max TabSearchMetrics.visibleRows (area.Height*7/10/Dpi.scale TabSearchMetrics.rowHeight-2)
        let width = max 640 (int(float area.Width/2.0/Dpi.currentFactor()))
        let search = TabSearchForm(entries,[],pick=choose,within=within,prompt=prompt,
                                   rows=rows,width=width)
        search.Show()
    interface IWindowClosePicker with
        member _.show(owner,windows) =
            let identity hwnd =
                let mutable pid = 0
                let tid = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
                pid,tid
            let identities = windows |> List.map(fun (hwnd,_,_) -> hwnd,identity hwnd) |> Map.ofList
            let close selected =
                for hwnd in selected do
                    if WinUserApi.IsWindow hwnd && not(PinnedTabs.contains hwnd) && identity hwnd=identities.[hwnd] then
                        OS().windowFromHwnd(hwnd).close()
            let search = TabSearchForm(SplitPaneList.entries windows,[],pickMany=close,
                                       confirmText=(fun count -> String.Format(tr Strings.TabMenu.closeSelectedCount,count)),
                                       blocked=PinnedTabs.contains,prompt=tr Strings.TabMenu.closeWindows,screen=Screen.FromHandle(owner))
            search.Show()
    interface ISplitPanePicker with
        member _.show(owner,_,windows,choose) = open' (owner.RectangleToScreen(owner.ClientRectangle)) (tr Strings.TabMenu.splitSearch) windows choose
        member _.showForMerge(strip,prompt,confirmText,windows,choose) =
            let search = TabSearchForm(SplitPaneList.entries windows,[],pickMany=List.iter choose,
                                       confirmText=(fun count -> String.Format(confirmText,count)),
                                       prompt=prompt,screen=Screen.FromHandle(strip))
            search.Show()
        member _.showWithin(within,prompt,windows,choose) = open' within prompt windows choose
