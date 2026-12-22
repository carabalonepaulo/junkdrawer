using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace JunkDrawer;

public partial class JunkDrawerModSystem
{
    public override void StartClientSide(ICoreClientAPI api)
    {
        ClientApi = api;
        api.Event.LeaveWorld += OnClientLeaveWorld;
    }

    private void OnClientLeaveWorld()
    {
        _clientConfigSynced = false;
        _clientConfigRevision = 0;
        ClientConfig = new JunkDrawerConfig();
    }

    private void DisposeClient()
    {
        if (ClientApi != null)
        {
            try { ClientApi.Event.LeaveWorld -= OnClientLeaveWorld; } catch { }
        }
    }

    /// <summary>
    /// Called after the client received a new slot count from the server. Existing client-side
    /// trash states are resized and an open inventory dialog is rebuilt to show the new slot count.
    /// </summary>
    private void OnClientTrashSlotCountChanged(int newCount)
    {
        ICoreClientAPI? capi = ClientApi;
        if (capi == null) return;

        try
        {
            foreach (var player in capi.World.AllPlayers)
            {
                if (player?.InventoryManager?.GetOwnInventory("backpack") is InventoryPlayerBackpacks inv)
                {
                    TrashState.For(inv).SetCount(newCount);
                }
            }
        }
        catch (Exception e)
        {
            capi.Logger.Warning("[JunkDrawer] Could not resize client trash slots: {0}", e.Message);
        }

        RecomposeOpenInventoryDialog(capi);
    }

    private static void RecomposeOpenInventoryDialog(ICoreClientAPI capi)
    {
        try
        {
            foreach (var dlg in capi.Gui.OpenedGuis)
            {
                if (dlg is GuiDialogInventory invDlg && invDlg.IsOpened())
                {
                    invDlg.ComposeGui(false);
                    break;
                }
            }
        }
        catch (Exception e)
        {
            capi.Logger.Warning("[JunkDrawer] Could not recompose the inventory dialog: {0}", e.Message);
        }
    }
}
