using System;
using System.Collections.Generic;
using Eternal.Shared;
using UnityEngine;

// Minimal prototype IMGUI views for Account Login/Register and Character Selection (Phase 006).
internal sealed class AuthLobbyUI
{
    private string usernameInput = string.Empty;
    private string passwordInput = string.Empty;
    private string newCharNameInput = string.Empty;

    public void ClearPasswords() => passwordInput = string.Empty;
    public void ClearNewCharacterInput() => newCharNameInput = string.Empty;

    public void DrawConnecting(string status, bool online, Action onToggleOnline)
    {
        float w = 360f, h = 136f;
        float x = (Screen.width - w) * 0.5f;
        float y = (Screen.height - h) * 0.5f;

        GUI.Box(new Rect(x, y, w, h), "Eternal MMORPG — Server Connection");
        GUI.Label(new Rect(x + 18f, y + 38f, w - 36f, 24f), status);
        GUI.Label(new Rect(x + 18f, y + 64f, w - 36f, 20f), "Loopback prototype (127.0.0.1:47777)");
        if (GUI.Button(new Rect(x + 18f, y + 94f, 130f, 28f), online ? "Disconnect" : "Reconnect"))
            onToggleOnline();
    }

    public void DrawLogin(
        string status,
        string feedback,
        Action<string, string> onLogin,
        Action<string, string> onRegister,
        Action onDisconnect)
    {
        float w = 390f, h = 258f;
        float x = (Screen.width - w) * 0.5f;
        float y = (Screen.height - h) * 0.5f;

        GUI.Box(new Rect(x, y, w, h), "Eternal MMORPG — Account Login (Phase 006)");

        GUI.Label(new Rect(x + 18f, y + 32f, w - 36f, 20f), "Local prototype — test accounts only");
        GUI.Label(new Rect(x + 18f, y + 62f, 92f, 24f), "Username:");
        usernameInput = GUI.TextField(new Rect(x + 112f, y + 60f, w - 130f, 24f), usernameInput, AccountProtocol.MaxNameLength);

        GUI.Label(new Rect(x + 18f, y + 96f, 92f, 24f), "Password:");
        passwordInput = GUI.PasswordField(new Rect(x + 112f, y + 94f, w - 130f, 24f), passwordInput, '*', AccountProtocol.MaxPasswordLength);

        GUI.Label(new Rect(x + 18f, y + 126f, w - 36f, 20f), "Rules: user 3-20 [A-Za-z0-9_], pass 6-64 chars (no spaces)");

        if (GUI.Button(new Rect(x + 18f, y + 154f, 110f, 30f), "Login"))
            onLogin(usernameInput.Trim(), passwordInput);

        if (GUI.Button(new Rect(x + 138f, y + 154f, 110f, 30f), "Register"))
            onRegister(usernameInput.Trim(), passwordInput);

        if (GUI.Button(new Rect(x + 258f, y + 154f, 114f, 30f), "Disconnect"))
            onDisconnect();

        if (!string.IsNullOrEmpty(feedback))
            GUI.Label(new Rect(x + 18f, y + 196f, w - 36f, 44f), feedback);
        else
            GUI.Label(new Rect(x + 18f, y + 204f, w - 36f, 24f), status.Length > 26 ? status.Substring(0, 26) : status);
    }

    public void DrawCharacterSelect(
        string username,
        IReadOnlyList<CharacterSummary> characters,
        int maxSlots,
        string selectedCharacterId,
        string feedback,
        Action<string> onSelect,
        Action<string> onEnterWorld,
        Action<string> onCreate,
        Action onRefresh,
        Action onLogout)
    {
        float w = 480f, h = 390f;
        float x = (Screen.width - w) * 0.5f;
        float y = (Screen.height - h) * 0.5f;

        GUI.Box(new Rect(x, y, w, h), $"Character Select — {username} ({characters.Count}/{maxSlots})");

        float rowY = y + 36f;
        if (characters.Count == 0)
        {
            GUI.Label(new Rect(x + 18f, rowY + 8f, w - 36f, 24f), "No characters yet. Create a villager below to enter Map_A.");
        }
        else
        {
            for (int i = 0; i < characters.Count && i < 6; i++)
            {
                var ch = characters[i];
                bool selected = ch.CharacterId == selectedCharacterId;
                string label = $"{(selected ? "> " : "  ")}{ch.Name}   [{ch.MapId}  X:{ch.X:F2}  Z:{ch.Z:F2}]";
                if (GUI.Button(new Rect(x + 18f, rowY, w - 36f, 30f), label))
                    onSelect(ch.CharacterId);
                rowY += 34f;
            }
        }

        float actionY = y + 244f;
        bool hasSelection = !string.IsNullOrEmpty(selectedCharacterId);
        GUI.enabled = hasSelection;
        if (GUI.Button(new Rect(x + 18f, actionY, 150f, 30f), "Enter World"))
            onEnterWorld(selectedCharacterId);
        GUI.enabled = true;

        if (GUI.Button(new Rect(x + 178f, actionY, 100f, 30f), "Refresh"))
            onRefresh();

        if (GUI.Button(new Rect(x + 288f, actionY, 174f, 30f), "Logout"))
            onLogout();

        float createY = y + 286f;
        GUI.Label(new Rect(x + 18f, createY, 118f, 24f), "New Character:");
        newCharNameInput = GUI.TextField(new Rect(x + 136f, createY, 210f, 24f), newCharNameInput, AccountProtocol.MaxNameLength);
        if (GUI.Button(new Rect(x + 354f, createY - 1f, 108f, 26f), "Create"))
            onCreate(newCharNameInput.Trim());

        GUI.Label(new Rect(x + 18f, y + 318f, w - 36f, 20f), "All new characters start as an ordinary villager in Map_A.");
        if (!string.IsNullOrEmpty(feedback))
            GUI.Label(new Rect(x + 18f, y + 344f, w - 36f, 36f), feedback);
    }

    public static string FriendlyAuthError(string code) => code switch
    {
        AccountProtocol.ErrExists => "Username already exists. Choose another name or Login.",
        AccountProtocol.ErrCredentials => "Invalid username or password.",
        AccountProtocol.ErrInvalid => "Invalid format (user 3-20 [A-Za-z0-9_], pass 6-64 no spaces).",
        AccountProtocol.ErrRateLimit => "Too many failed attempts. Please wait 30 seconds.",
        AccountProtocol.ErrStorage => "Server storage error. Please retry.",
        _ => "Auth error: " + code
    };

    public static string FriendlyCharError(string code) => code switch
    {
        AccountProtocol.ErrExists => "Character name is already taken.",
        AccountProtocol.ErrSlots => "Character slot limit reached for this account.",
        AccountProtocol.ErrUnauthorized => "Character ownership check failed.",
        AccountProtocol.ErrInUse => "That character is already logged in on another client.",
        AccountProtocol.ErrNotSelected => "Please select a character first.",
        AccountProtocol.ErrInvalid => "Invalid character name (3-20 [A-Za-z0-9_]).",
        AccountProtocol.ErrStorage => "Server storage error while accessing character.",
        _ => "Character error: " + code
    };
}
