using Unity.Netcode;

namespace Y4NGZAnklager
{
    /// <summary>The Anklager speaks in the chat. The lines are in <see cref="AnklagerChatLines"/>.</summary>
    internal static class AnklagerChat
    {
        /// <summary>
        /// Host only: sends <paramref name="line"/> to everyone as a system chat line, unless the host switched the
        /// chat lines off. A null or empty line sends nothing, so a caller can pass a line that may not apply.
        /// </summary>
        internal static void Send(string line)
        {
            NetworkManager network = NetworkManager.Singleton;
            HUDManager hud = HUDManager.Instance;
            if (string.IsNullOrEmpty(line) || network == null || !network.IsServer || hud == null || !Plugin.ModConfig.ChatMessages.Value)
                return;

            hud.AddTextToChatOnServer(line);
        }
    }
}
