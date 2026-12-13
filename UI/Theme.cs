using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Config;
using Dalamud.Interface.Utility;

namespace KulasReChords.UI;

public class Palette
{
    public Vector4 Bg, Bg2, Panel, Raised, Line, Border, Text, Muted, Accent, OnAccent, AccentText, AccentBg, Danger;

    public Palette(string hexes)
    {
        var h = hexes.Split(' ');
        Bg = Hex(h[0]); Bg2 = Hex(h[1]); Panel = Hex(h[2]); Raised = Hex(h[3]); Line = Hex(h[4]); Border = Hex(h[5]);
        Text = Hex(h[6]); Muted = Hex(h[7]); Accent = Hex(h[8]); OnAccent = Hex(h[9]); AccentText = Hex(h[10]); AccentBg = Hex(h[11]); Danger = Hex(h[12]);
    }

    private static Vector4 Hex(string s)
    {
        var v = uint.Parse(s.TrimStart('#'), NumberStyles.HexNumber);
        return new Vector4(((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, 1f);
    }
}

/// <summary>Colour themes modelled on the game's own theme list. Colours were picked by eye, so they are close, not exact.</summary>
public static class Theme
{
    public static readonly string[] Names = { "Dark", "Light", "Classic FF", "Clear Blue", "Clear White", "Clear Green", "Clear Grey", "Clear Pink" };

    //                                   bg      bg2     panel   raised  line    border  text    muted   accent  onacc   acctext accbg   danger
    private static readonly Dictionary<string, Palette> Palettes = new()
    {
        ["Dark"] = new("#262626 #1a1a1a #333333 #404040 #4d4d4d #5c5c5c #f2f0ea #b8b5ad #d9b25f #1a1508 #f0cf85 #4a3d1c #f3a092"),
        ["Light"] = new("#f1dfc0 #e4cfa9 #f8ebd2 #ead9b8 #c9b089 #a8895c #3a2a18 #6b5538 #5a3d1e #fff3dc #5a3d1e #e6cc9a #a0301c"),
        ["Classic FF"] = new("#14108f #0d0a6b #1f1bb0 #2a27c4 #4744d8 #8c8af0 #ffffff #c9c8f5 #8fa6ff #0a0850 #ffffff #3b38d9 #ffb3a6"),
        ["Clear Blue"] = new("#0f2a66 #0a1d4a #17387f #1f4696 #3562b8 #4d7bd1 #f2f6ff #b5c6ea #7fb0ff #06183d #a9c8ff #1f4696 #ffb0a3"),
        ["Clear White"] = new("#d9dce0 #c5c9cf #e8eaed #cfd3d8 #b0b5bc #8f959e #3b2f2f #5a5560 #55595f #ffffff #3b3f45 #c0c5cc #a0301c"),
        ["Clear Green"] = new("#1f5a14 #154210 #2a6e1c #358224 #4da338 #6dbb55 #f3fbef #c4e3b8 #a6e07f #0f2e08 #c9f0b0 #2f7a20 #ffc0b0"),
        ["Clear Grey"] = new("#3a3f47 #2c3036 #474d56 #555c66 #6b737e #7d8590 #f1f2f4 #c0c5cc #d0d4da #1e2126 #e6e9ed #555c66 #ffb0a3"),
        ["Clear Pink"] = new("#e6a3d6 #d98cc7 #efbde3 #dd97cc #c97ab6 #b85aa3 #3d1f36 #5e3554 #c0389f #ffffff #8a1f70 #f3c6e8 #8f1f1f"),
    };

    /// <summary>The number the game stores for its theme setting, or null if it could not be read.</summary>
    public static uint? GameThemeNumber()
    {
        try
        {
            return Svc.GameConfig.TryGet(SystemConfigOption.ColorThemeType, out uint value) ? value : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Resolves the configured theme name ("Match" follows the game) to a theme in Names.</summary>
    public static string Resolve(string configured)
    {
        if (configured != "Match") return Palettes.ContainsKey(configured) ? configured : "Dark";

        // Assumed order of the game's theme numbers; not yet checked in game for every theme.
        var n = GameThemeNumber();
        return n.HasValue && n.Value < Names.Length ? Names[n.Value] : "Dark";
    }

    public static Palette Get(string configured) => Palettes[Resolve(configured)];

    public static float FontScale(int size) => size switch { 0 => 1.0f, 2 => 1.45f, _ => 1.2f };

    /// <summary>Pushes colours and sizes for the window. Returns (colour count, style var count) to pass to Pop.</summary>
    public static (int Colors, int Vars) Push(Palette p, int size)
    {
        var colors = 0;
        void C(ImGuiCol col, Vector4 v) { ImGui.PushStyleColor(col, v); colors++; }

        C(ImGuiCol.WindowBg, p.Bg);
        C(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0));
        C(ImGuiCol.PopupBg, p.Panel);
        C(ImGuiCol.Border, p.Border);
        C(ImGuiCol.Text, p.Text);
        C(ImGuiCol.TextDisabled, p.Muted);
        C(ImGuiCol.FrameBg, p.Panel);
        C(ImGuiCol.FrameBgHovered, p.Raised);
        C(ImGuiCol.FrameBgActive, p.Raised);
        C(ImGuiCol.TitleBg, p.AccentBg);
        C(ImGuiCol.TitleBgActive, p.AccentBg);
        C(ImGuiCol.TitleBgCollapsed, p.AccentBg);
        C(ImGuiCol.Button, p.Raised);
        C(ImGuiCol.ButtonHovered, p.Line);
        C(ImGuiCol.ButtonActive, p.Border);
        C(ImGuiCol.Header, p.Raised);
        C(ImGuiCol.HeaderHovered, p.Line);
        C(ImGuiCol.HeaderActive, p.Border);
        C(ImGuiCol.Tab, p.Bg2);
        C(ImGuiCol.TabHovered, p.Raised);
        C(ImGuiCol.TabActive, p.AccentBg);
        C(ImGuiCol.ScrollbarBg, p.Bg2);
        C(ImGuiCol.ScrollbarGrab, p.Border);
        C(ImGuiCol.ScrollbarGrabHovered, p.Muted);
        C(ImGuiCol.ScrollbarGrabActive, p.Muted);
        C(ImGuiCol.CheckMark, p.Accent);
        C(ImGuiCol.Separator, p.Line);

        var s = ImGuiHelpers.GlobalScale * FontScale(size);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, (size == 0 ? 16f : 26f) * ImGuiHelpers.GlobalScale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 6f * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8f, 7f) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 8f) * s);
        return (colors, 5);
    }

    public static void Pop((int Colors, int Vars) pushed)
    {
        ImGui.PopStyleVar(pushed.Vars);
        ImGui.PopStyleColor(pushed.Colors);
    }
}
