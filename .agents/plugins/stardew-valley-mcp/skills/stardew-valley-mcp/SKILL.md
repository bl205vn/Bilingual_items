---
name: stardew-valley-mcp
description: Connect to the running Stardew Valley SMAPI session via the project-local StardewValley-MCP server (read-only by default) to inspect runtime state, UI menus, inventory, and world context during Bilingual_items testing.
---

# StardewValley-MCP (Workspace-Only)

This project-local plugin wraps `luy-0/StardewValley-MCP` (`0.1.0a3`, protocol `stardew_valley.mcp.v1`) strictly for `e:\Sao lưu\Bilingual_items`.

## Activation Checklist (First Time)

1. Launch Stardew Valley via SMAPI and load a save so `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\StardewValleyMCP\config.json` is generated.
2. Copy `Host`, `Port`, and `SharedSecretBase64` into `.agents/plugins/stardew-valley-mcp/mcp_config.json` (`STARDEW_VALLEY_MCP_HOST`, `STARDEW_VALLEY_MCP_PORT`, `STARDEW_VALLEY_MCP_SHARED_SECRET`). Never commit or print `SharedSecretBase64`.
3. Remove `"disabled": true` from `.agents/plugins/stardew-valley-mcp/plugin.json` (or enable the plugin in Antigravity).

## Safety Rules

- Runs in read-only mode (`serve`) by default. Only add `--allow-write` if explicit controlled actions are needed.
- Always inspect live game state via read-only tools (`stardew_query_runtime`, `stardew_query_inventory`, `stardew_query_ui`, etc.) after loading a save.
