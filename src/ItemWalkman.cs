using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace Walkman
{
    /// <summary>
    /// The Walkman item. Right-click: play / pause. Sneak + right-click: open the menu.
    /// The tooltip shows what is playing. Everything happens on the holder's own client.
    /// </summary>
    public class ItemWalkman : Item
    {
        private WorldInteraction[] help;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            help = new[]
            {
                new WorldInteraction { ActionLangCode = "walkman:help-playpause", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "walkman:help-menu", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift" }
            };
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel,
            bool firstEvent, ref EnumHandHandling handling)
        {
            handling = EnumHandHandling.PreventDefault;
            if (!firstEvent || api.Side != EnumAppSide.Client) return;
            if (byEntity is not EntityPlayer ep || ep.PlayerUID != (api as ICoreClientAPI)?.World.Player?.PlayerUID) return;

            WalkmanClient wm = api.ModLoader.GetModSystem<WalkmanModSystem>()?.Client;
            if (wm == null) return;
            // Not connected yet: the menu explains what to do instead of a silent click.
            if (byEntity.Controls.ShiftKey || wm.Status != YtmStatus.Connected) wm.OpenDialog();
            else wm.TogglePlay();
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            if (world.Side != EnumAppSide.Client) return;
            WalkmanClient wm = world.Api.ModLoader.GetModSystem<WalkmanModSystem>()?.Client;
            if (wm != null) dsc.AppendLine(wm.NowPlayingLine());
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            return help.Append(base.GetHeldInteractionHelp(inSlot));
        }
    }
}
