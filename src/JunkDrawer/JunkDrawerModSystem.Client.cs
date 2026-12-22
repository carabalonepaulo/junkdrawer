using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace JunkDrawer;

public partial class JunkDrawerModSystem
{
    private ImageSurface? _trashIconSurface;

    public override void StartClientSide(ICoreClientAPI api)
    {
        ClientApi = api;
        api.Event.LeaveWorld += OnClientLeaveWorld;
        RegisterTrashIcon(api);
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
            try { ClientApi.Gui.Icons.CustomIcons.Remove(ItemSlotTrash.IconCode); } catch { }
        }
        _trashIconSurface?.Dispose();
        _trashIconSurface = null;
    }

    /// <summary>
    /// Loads the rasterized trash can icon and registers it as a custom slot background icon.
    /// The inventory slot grid draws <see cref="ItemSlot.BackgroundIcon"/> through the icon
    /// handler into the slot background texture (centered and tinted by the slot grid).
    /// </summary>
    private void RegisterTrashIcon(ICoreClientAPI api)
    {
        try
        {
            _trashIconSurface = GuiElement.getImageSurfaceFromAsset(api, new AssetLocation(ModId, "textures/gui/trashcan.png"));
            api.Gui.Icons.CustomIcons[ItemSlotTrash.IconCode] = DrawTrashIcon;
        }
        catch (Exception e)
        {
            _trashIconSurface?.Dispose();
            _trashIconSurface = null;
            api.Logger.Warning("[JunkDrawer] Could not load the trash slot icon: {0}", e.Message);
        }
    }

    private void DrawTrashIcon(Context cr, int x, int y, float width, float height, double[] rgba)
    {
        ImageSurface? icon = _trashIconSurface;
        if (icon == null || width <= 0 || height <= 0) return;

        // The slot grid builds the icon rectangle from a truncated padding (2 * (int)padding), which
        // nudges the icon towards the top-left at fractional GUI scales (for example 1.25). Center
        // the icon on the slot surface instead so the trash can sits exactly in the middle.
        double drawX = x;
        double drawY = y;
        if (cr.GetTarget() is ImageSurface target && target.Width > 0 && target.Height > 0)
        {
            drawX = (target.Width - width) / 2.0;
            drawY = (target.Height - height) / 2.0;
        }

        using var pattern = new SurfacePattern(icon);
        pattern.Filter = Filter.Best;

        cr.Save();
        try
        {
            cr.Translate(drawX, drawY);
            cr.Scale(width / icon.Width, height / icon.Height);
            // Draw the icon as a silhouette in the color the slot grid asks for. For slot
            // background icons that is a dark, translucent tint (black at 20% alpha), which
            // keeps the trash can subtle and readable behind items.
            cr.SetSourceRGBA(rgba ?? new[] { 0.0, 0.0, 0.0, 0.2 });
            cr.Mask(pattern);
        }
        finally
        {
            cr.Restore();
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
