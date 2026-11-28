namespace SSPlayer.Services;

/// <summary>
/// Provides the embedded, zero-dependency, offline PWA-ready Mobile Remote web UI
/// served by <see cref="WebRemoteService"/> on local Wi-Fi.
/// </summary>
internal static class WebRemoteUi
{
    public static string GetManifestJson() => """
{
  "name": "SS Player Remote",
  "short_name": "SS Remote",
  "start_url": "/",
  "display": "standalone",
  "background_color": "#06080D",
  "theme_color": "#06080D",
  "orientation": "portrait",
  "icons": [
    {
      "src": "data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 128 128'%3E%3Cdefs%3E%3ClinearGradient id='g' x1='0' y1='0' x2='1' y2='1'%3E%3Cstop offset='0%25' stop-color='%2300D2FF'/%3E%3Cstop offset='100%25' stop-color='%233A7BD5'/%3E%3C/linearGradient%3E%3C/defs%3E%3Crect width='128' height='128' rx='30' fill='%230B0F19'/%3E%3Cpath d='M48 36l46 28-46 28V36z' fill='url(%23g)'/%3E%3C/svg%3E",
      "sizes": "128x128",
      "type": "image/svg+xml"
    }
  ]
}
""";

    public static string GetHtml() => """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no, viewport-fit=cover">
<meta name="theme-color" content="#06080D">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<link rel="manifest" href="/manifest.json">
<link rel="icon" type="image/svg+xml" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Crect width='64' height='64' rx='16' fill='%230B0F19'/%3E%3Cpath d='M24 18l24 14-24 14V18z' fill='%2300D2FF'/%3E%3C/svg%3E">
<title>SS Player — Studio Remote</title>
<style>
  :root {
    --bg: #06080D;
    --surface: rgba(18, 22, 34, 0.72);
    --surface-strong: rgba(24, 30, 46, 0.88);
    --surface-hover: rgba(255, 255, 255, 0.09);
    --border: rgba(255, 255, 255, 0.085);
    --border-bright: rgba(255, 255, 255, 0.16);
    --accent: #00D2FF;
    --accent-rgb: 0, 210, 255;
    --accent-secondary: #5B6EFF;
    --accent-glow: rgba(0, 210, 255, 0.34);
    --text: #F4F7FB;
    --text-dim: #9AA6BC;
    --text-muted: #5F6B82;
    --ok: #10E896;
    --warn: #FFB020;
    --danger: #FF5468;
    --nav-h: 72px;
    --radius-lg: 22px;
    --radius-md: 16px;
    --radius-sm: 12px;
  }

  * {
    box-sizing: border-box;
    margin: 0;
    padding: 0;
    -webkit-tap-highlight-color: transparent;
  }

  html, body {
    height: 100%;
    overflow: hidden;
    background: var(--bg);
    color: var(--text);
    font-family: -apple-system, BlinkMacSystemFont, "SF Pro Display", "Segoe UI", Roboto, Inter, sans-serif;
    -webkit-font-smoothing: antialiased;
    user-select: none;
    overscroll-behavior: none;
  }

  /* Ambient dynamic OLED aura */
  .ambient-layer {
    position: fixed;
    inset: 0;
    pointer-events: none;
    z-index: 0;
    overflow: hidden;
  }
  .orb {
    position: absolute;
    border-radius: 50%;
    filter: blur(85px);
    opacity: 0.28;
    transition: opacity 0.8s ease, background 0.8s ease, transform 4s ease-in-out;
  }
  .orb-1 {
    width: 340px;
    height: 340px;
    top: -110px;
    left: -80px;
    background: radial-gradient(circle, rgba(var(--accent-rgb), 0.75), transparent 70%);
  }
  .orb-2 {
    width: 300px;
    height: 300px;
    bottom: 60px;
    right: -90px;
    background: radial-gradient(circle, rgba(91, 110, 255, 0.58), transparent 70%);
  }
  body.is-playing .orb-1 {
    opacity: 0.42;
    animation: floatOrb 9s ease-in-out infinite alternate;
  }
  body.is-playing .orb-2 {
    opacity: 0.34;
    animation: floatOrb 11s ease-in-out infinite alternate-reverse;
  }
  body.is-paused .orb { opacity: 0.16; }
  body.is-offline .orb-1 { background: radial-gradient(circle, rgba(255, 84, 104, 0.55), transparent 70%); opacity: 0.25; }

  @keyframes floatOrb {
    0% { transform: translate(0, 0) scale(1); }
    100% { transform: translate(22px, 18px) scale(1.1); }
  }

  /* App Shell */
  .app-shell {
    position: relative;
    z-index: 1;
    display: flex;
    flex-direction: column;
    height: 100dvh;
    max-width: 520px;
    margin: 0 auto;
    padding-top: env(safe-area-inset-top);
  }

  /* Header */
  .topbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 12px 16px 8px;
    gap: 10px;
    flex-shrink: 0;
  }

  .brand-pill {
    display: flex;
    align-items: center;
    gap: 10px;
    background: var(--surface);
    backdrop-filter: blur(18px);
    -webkit-backdrop-filter: blur(18px);
    border: 1px solid var(--border);
    padding: 7px 12px 7px 9px;
    border-radius: 999px;
    box-shadow: inset 0 1px 0 rgba(255,255,255,0.06);
  }
  .brand-logo {
    width: 24px;
    height: 24px;
    border-radius: 8px;
    background: linear-gradient(135deg, rgba(var(--accent-rgb), 0.25), rgba(91,110,255,0.22));
    border: 1px solid rgba(var(--accent-rgb), 0.45);
    display: grid;
    place-items: center;
    color: var(--accent);
  }
  .brand-name {
    font-size: 13.5px;
    font-weight: 700;
    letter-spacing: 0.2px;
  }
  .live-badge {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    font-size: 11px;
    font-weight: 600;
    padding: 3px 8px;
    border-radius: 999px;
    background: rgba(255,255,255,0.05);
    color: var(--text-dim);
  }
  .live-badge.playing { color: var(--ok); background: rgba(16, 232, 150, 0.12); }
  .live-badge.paused { color: var(--warn); background: rgba(255, 176, 32, 0.12); }
  .live-badge.offline { color: var(--danger); background: rgba(255, 84, 104, 0.14); }

  .eq-mini {
    display: inline-flex;
    align-items: flex-end;
    gap: 1.5px;
    height: 10px;
  }
  .eq-mini span {
    width: 2px;
    height: 4px;
    border-radius: 2px;
    background: currentColor;
  }
  .live-badge.playing .eq-mini span:nth-child(1) { animation: eqBounce 0.7s infinite ease-in-out; }
  .live-badge.playing .eq-mini span:nth-child(2) { animation: eqBounce 0.55s 0.15s infinite ease-in-out; }
  .live-badge.playing .eq-mini span:nth-child(3) { animation: eqBounce 0.8s 0.3s infinite ease-in-out; }
  @keyframes eqBounce {
    0%, 100% { height: 3px; }
    50% { height: 10px; }
  }

  .topbar-actions {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .icon-pill {
    width: 38px;
    height: 38px;
    border-radius: 50%;
    border: 1px solid var(--border);
    background: var(--surface);
    backdrop-filter: blur(18px);
    -webkit-backdrop-filter: blur(18px);
    color: var(--text-dim);
    display: grid;
    place-items: center;
    cursor: pointer;
    transition: transform 0.14s ease, background 0.2s ease, color 0.2s ease, border-color 0.2s ease;
  }
  .icon-pill:active { transform: scale(0.9); }
  .icon-pill.locked { color: var(--warn); border-color: rgba(255, 176, 32, 0.4); }
  .icon-pill.unlocked { color: var(--accent); border-color: rgba(var(--accent-rgb), 0.35); }

  /* Main Content Viewport */
  .views-wrap {
    position: relative;
    flex: 1;
    overflow-y: auto;
    overflow-x: hidden;
    padding: 6px 16px calc(var(--nav-h) + env(safe-area-inset-bottom) + 18px);
    scrollbar-width: none;
  }
  .views-wrap::-webkit-scrollbar { display: none; }

  .view {
    display: none;
    flex-direction: column;
    gap: 14px;
    animation: fadeSlideUp 0.22s cubic-bezier(0.2, 0.8, 0.2, 1);
  }
  .view.active { display: flex; }
  @keyframes fadeSlideUp {
    from { opacity: 0; transform: translateY(8px); }
    to { opacity: 1; transform: translateY(0); }
  }

  /* Glass Cards */
  .glass-card {
    background: var(--surface);
    backdrop-filter: blur(24px) saturate(150%);
    -webkit-backdrop-filter: blur(24px) saturate(150%);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 16px;
    box-shadow: inset 0 1px 0 rgba(255,255,255,0.065), 0 16px 36px rgba(0, 0, 0, 0.42);
  }

  /* Hero Stage */
  .hero-stage {
    position: relative;
    overflow: hidden;
    padding: 18px 16px 16px;
  }
  .hero-visual {
    position: relative;
    width: 100%;
    height: 152px;
    border-radius: 16px;
    background: linear-gradient(145deg, rgba(255,255,255,0.045), rgba(var(--accent-rgb), 0.08));
    border: 1px solid rgba(255,255,255,0.07);
    overflow: hidden;
    display: flex;
    align-items: center;
    justify-content: center;
    margin-bottom: 14px;
  }
  .cover-backdrop {
    position: absolute;
    inset: -20px;
    width: calc(100% + 40px);
    height: calc(100% + 40px);
    object-fit: cover;
    filter: blur(24px) saturate(150%) brightness(0.45);
    opacity: 0;
    transition: opacity 0.4s ease;
  }
  .cover-art {
    position: relative;
    z-index: 2;
    height: 126px;
    width: 126px;
    object-fit: cover;
    border-radius: 14px;
    box-shadow: 0 12px 28px rgba(0,0,0,0.65);
    border: 1px solid rgba(255,255,255,0.18);
    display: none;
  }
  .hero-stage.has-cover .cover-backdrop { opacity: 1; }
  .hero-stage.has-cover .cover-art { display: block; }
  .hero-stage.has-cover .cinema-stage { display: none; }

  .cinema-stage {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 12px;
    z-index: 1;
    width: 100%;
    padding: 0 18px;
  }
  .spectrum {
    display: flex;
    align-items: flex-end;
    justify-content: center;
    gap: 5px;
    height: 44px;
  }
  .spectrum span {
    width: 4px;
    height: 8px;
    border-radius: 4px;
    background: linear-gradient(to top, var(--accent), rgba(255,255,255,0.85));
    opacity: 0.35;
    transition: height 0.25s ease, opacity 0.3s ease;
  }
  body.is-playing .spectrum span {
    opacity: 0.92;
    animation: specWave 1.15s ease-in-out infinite alternate;
  }
  .spectrum span:nth-child(2n) { animation-delay: 0.18s !important; animation-duration: 0.9s !important; }
  .spectrum span:nth-child(3n) { animation-delay: 0.35s !important; animation-duration: 1.3s !important; }
  .spectrum span:nth-child(5n) { animation-delay: 0.5s !important; animation-duration: 0.8s !important; }
  @keyframes specWave {
    0% { height: 7px; opacity: 0.45; }
    100% { height: 40px; opacity: 1; }
  }

  .hero-badges {
    position: absolute;
    top: 10px;
    left: 10px;
    right: 10px;
    z-index: 3;
    display: flex;
    justify-content: space-between;
    align-items: center;
    pointer-events: none;
  }
  .badge-chip {
    font-size: 10.5px;
    font-weight: 700;
    letter-spacing: 0.3px;
    padding: 4px 9px;
    border-radius: 999px;
    background: rgba(6, 8, 13, 0.72);
    backdrop-filter: blur(10px);
    -webkit-backdrop-filter: blur(10px);
    border: 1px solid rgba(255,255,255,0.12);
    color: var(--text-dim);
  }
  .badge-chip.accent {
    color: var(--accent);
    border-color: rgba(var(--accent-rgb), 0.35);
  }

  .media-title {
    font-size: 17px;
    font-weight: 700;
    line-height: 1.32;
    letter-spacing: -0.2px;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
    margin-bottom: 10px;
  }

  .quick-meta-row {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-bottom: 4px;
  }
  .meta-pill {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 6px 11px;
    border-radius: 999px;
    background: rgba(255,255,255,0.055);
    border: 1px solid var(--border);
    font-size: 11.5px;
    font-weight: 600;
    color: var(--text-dim);
    cursor: pointer;
    max-width: 100%;
    transition: background 0.15s ease, transform 0.12s ease;
  }
  .meta-pill span {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    max-width: 155px;
  }
  .meta-pill:active { transform: scale(0.95); background: rgba(var(--accent-rgb), 0.16); color: var(--text); }
  .meta-pill svg { flex-shrink: 0; color: var(--accent); }

  /* Live Subtitle Mirror */
  #subMirror {
    display: none;
    margin-top: 10px;
    padding: 10px 13px;
    border-radius: 14px;
    background: rgba(6, 10, 18, 0.78);
    border: 1px solid rgba(var(--accent-rgb), 0.28);
    border-inline-start: 3px solid var(--accent);
    font-size: 13.5px;
    font-weight: 500;
    line-height: 1.48;
    color: #F8FBFF;
    text-align: center;
    box-shadow: 0 6px 18px rgba(0, 0, 0, 0.35);
    animation: fadeSlideUp 0.16s ease;
  }

  /* Custom Touch Scrubber */
  .scrubber-wrap {
    margin-top: 14px;
    position: relative;
  }
  .scrub-tooltip {
    position: absolute;
    bottom: 46px;
    left: 50%;
    transform: translateX(-50%) scale(0.9);
    background: var(--surface-strong);
    border: 1px solid rgba(var(--accent-rgb), 0.45);
    color: var(--text);
    padding: 5px 10px;
    border-radius: 10px;
    font-size: 12px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    white-space: nowrap;
    pointer-events: none;
    opacity: 0;
    box-shadow: 0 8px 20px rgba(0,0,0,0.55);
    transition: opacity 0.12s ease, transform 0.12s ease;
    z-index: 10;
  }
  .scrubber-wrap.scrubbing .scrub-tooltip {
    opacity: 1;
    transform: translateX(-50%) scale(1);
  }
  .scrub-touch-area {
    height: 34px;
    display: flex;
    align-items: center;
    cursor: pointer;
    touch-action: none;
    position: relative;
  }
  .scrub-rail {
    position: relative;
    width: 100%;
    height: 6px;
    border-radius: 999px;
    background: rgba(255, 255, 255, 0.11);
    overflow: visible;
    transition: height 0.15s ease;
  }
  .scrubber-wrap.scrubbing .scrub-rail { height: 9px; }
  .scrub-ab-band {
    position: absolute;
    top: 0;
    bottom: 0;
    border-radius: 999px;
    background: rgba(255, 176, 32, 0.55);
    pointer-events: none;
    display: none;
    z-index: 1;
  }
  .scrub-chapters {
    position: absolute;
    inset: 0;
    pointer-events: none;
    z-index: 2;
  }
  .scrub-chap-tick {
    position: absolute;
    top: -1px;
    bottom: -1px;
    width: 2px;
    background: rgba(255,255,255,0.6);
    border-radius: 2px;
  }
  .scrub-fill {
    position: absolute;
    left: 0;
    top: 0;
    bottom: 0;
    width: 0%;
    border-radius: 999px;
    background: linear-gradient(90deg, var(--accent-secondary), var(--accent));
    box-shadow: 0 0 12px var(--accent-glow);
    z-index: 3;
    pointer-events: none;
  }
  .scrub-thumb {
    position: absolute;
    top: 50%;
    left: 0%;
    width: 16px;
    height: 16px;
    border-radius: 50%;
    background: #FFFFFF;
    border: 3px solid var(--accent);
    transform: translate(-50%, -50%);
    box-shadow: 0 0 14px var(--accent-glow), 0 2px 6px rgba(0,0,0,0.6);
    z-index: 4;
    pointer-events: none;
    transition: transform 0.12s ease;
  }
  .scrubber-wrap.scrubbing .scrub-thumb {
    transform: translate(-50%, -50%) scale(1.32);
  }
  .time-meta {
    display: flex;
    justify-content: space-between;
    align-items: center;
    font-size: 12px;
    font-weight: 600;
    font-variant-numeric: tabular-nums;
    color: var(--text-dim);
    margin-top: 2px;
  }
  .time-toggle {
    cursor: pointer;
    padding: 2px 6px;
    margin-left: -6px;
    border-radius: 6px;
  }
  .time-toggle:active { background: rgba(255,255,255,0.08); }

  /* Main Transport Cluster */
  .transport-card {
    padding: 18px 14px 16px;
  }
  .transport-main {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    margin-bottom: 16px;
  }
  .t-btn {
    border: 1px solid var(--border);
    background: rgba(255, 255, 255, 0.045);
    color: var(--text);
    width: 48px;
    height: 48px;
    border-radius: 16px;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 1px;
    cursor: pointer;
    transition: transform 0.13s ease, background 0.16s ease, border-color 0.16s ease;
    position: relative;
  }
  .t-btn span.t-sub {
    font-size: 9px;
    font-weight: 700;
    color: var(--text-dim);
    line-height: 1;
  }
  .t-btn:active {
    transform: scale(0.9);
    background: rgba(var(--accent-rgb), 0.18);
    border-color: rgba(var(--accent-rgb), 0.45);
  }

  .hero-play-btn {
    width: 72px;
    height: 72px;
    border-radius: 26px;
    border: none;
    background: linear-gradient(135deg, var(--accent), var(--accent-secondary));
    color: #050810;
    display: grid;
    place-items: center;
    cursor: pointer;
    box-shadow: 0 10px 28px var(--accent-glow), inset 0 1px 1px rgba(255,255,255,0.5);
    transition: transform 0.15s cubic-bezier(0.2, 0.9, 0.3, 1.3), box-shadow 0.2s ease;
  }
  .hero-play-btn:active { transform: scale(0.91); }
  body.is-playing .hero-play-btn {
    border-radius: 50%;
    box-shadow: 0 0 0 6px rgba(var(--accent-rgb), 0.14), 0 12px 30px var(--accent-glow);
  }

  /* Quick Ribbon */
  .action-ribbon {
    display: grid;
    grid-template-columns: repeat(5, 1fr);
    gap: 8px;
  }
  .ribbon-btn {
    height: 42px;
    border-radius: 13px;
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.038);
    color: var(--text-dim);
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 5px;
    font-size: 11.5px;
    font-weight: 700;
    cursor: pointer;
    transition: transform 0.12s ease, background 0.15s ease, color 0.15s ease;
  }
  .ribbon-btn.skip-pill {
    grid-column: span 2;
    background: rgba(var(--accent-rgb), 0.13);
    border-color: rgba(var(--accent-rgb), 0.32);
    color: var(--accent);
  }
  .ribbon-btn:active { transform: scale(0.93); background: var(--surface-hover); color: var(--text); }
  .ribbon-btn.active {
    background: rgba(var(--accent-rgb), 0.22);
    border-color: var(--accent);
    color: var(--text);
  }

  /* Volume Rail Card */
  .vol-card {
    padding: 13px 16px;
    display: flex;
    align-items: center;
    gap: 12px;
  }
  .mute-btn {
    width: 38px;
    height: 38px;
    border-radius: 12px;
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.05);
    color: var(--text);
    display: grid;
    place-items: center;
    cursor: pointer;
    flex-shrink: 0;
    transition: transform 0.12s ease, color 0.15s ease, border-color 0.15s ease;
  }
  .mute-btn:active { transform: scale(0.9); }
  .mute-btn.muted { color: var(--danger); border-color: rgba(255, 84, 104, 0.45); background: rgba(255, 84, 104, 0.12); }

  .vol-touch-area {
    flex: 1;
    height: 32px;
    display: flex;
    align-items: center;
    cursor: pointer;
    touch-action: none;
    position: relative;
  }
  .vol-rail {
    position: relative;
    width: 100%;
    height: 7px;
    border-radius: 999px;
    background: rgba(255,255,255,0.1);
  }
  .vol-mid-mark {
    position: absolute;
    left: 50%;
    top: -2px;
    bottom: -2px;
    width: 2px;
    background: rgba(255,255,255,0.35);
    border-radius: 2px;
    pointer-events: none;
  }
  .vol-fill {
    position: absolute;
    left: 0;
    top: 0;
    bottom: 0;
    width: 50%;
    border-radius: 999px;
    background: linear-gradient(90deg, var(--accent), #48F0B4);
    pointer-events: none;
  }
  .vol-fill.boost {
    background: linear-gradient(90deg, var(--accent), var(--warn));
  }
  .vol-thumb {
    position: absolute;
    top: 50%;
    left: 50%;
    width: 15px;
    height: 15px;
    border-radius: 50%;
    background: #fff;
    border: 2.5px solid var(--accent);
    transform: translate(-50%, -50%);
    box-shadow: 0 2px 8px rgba(0,0,0,0.55);
    pointer-events: none;
  }
  .vol-readout {
    width: 48px;
    text-align: right;
    font-size: 13px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--text);
    flex-shrink: 0;
  }
  .vol-readout.boost { color: var(--warn); }

  /* Touchpad View */
  .gesture-pad {
    position: relative;
    height: 220px;
    border-radius: var(--radius-lg);
    background:
      radial-gradient(circle at var(--px, 50%) var(--py, 50%), rgba(var(--accent-rgb), 0.18), transparent 48%),
      radial-gradient(rgba(255,255,255,0.11) 1px, transparent 1px),
      rgba(13, 17, 27, 0.88);
    background-size: 100% 100%, 22px 22px, 100% 100%;
    border: 1px solid rgba(var(--accent-rgb), 0.22);
    box-shadow: inset 0 1px 0 rgba(255,255,255,0.08), 0 16px 36px rgba(0,0,0,0.48);
    touch-action: none;
    overflow: hidden;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 8px;
    cursor: grab;
  }
  .gesture-pad:active { cursor: grabbing; }
  .pad-hint {
    text-align: center;
    pointer-events: none;
    transition: opacity 0.18s ease;
  }
  .pad-hint-title {
    font-size: 14px;
    font-weight: 700;
    color: var(--text);
    margin-bottom: 4px;
  }
  .pad-hint-sub {
    font-size: 11.5px;
    color: var(--text-dim);
    line-height: 1.5;
  }
  .pad-hud {
    position: absolute;
    inset: 0;
    display: grid;
    place-items: center;
    font-size: 28px;
    font-weight: 800;
    letter-spacing: -0.5px;
    color: #fff;
    text-shadow: 0 4px 18px rgba(0,0,0,0.75);
    background: rgba(6, 8, 13, 0.35);
    opacity: 0;
    pointer-events: none;
    transition: opacity 0.15s ease;
  }
  .gesture-pad.active-hud .pad-hud { opacity: 1; }
  .gesture-pad.active-hud .pad-hint { opacity: 0.12; }

  .pad-ripple {
    position: absolute;
    width: 18px;
    height: 18px;
    border-radius: 50%;
    border: 2px solid var(--accent);
    transform: translate(-50%, -50%) scale(1);
    animation: rippleOut 0.55s ease-out forwards;
    pointer-events: none;
  }
  @keyframes rippleOut {
    to { transform: translate(-50%, -50%) scale(5.5); opacity: 0; }
  }

  .studio-grid {
    display: grid;
    grid-template-columns: repeat(2, 1fr);
    gap: 10px;
  }
  .studio-grid-3 {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 8px;
  }
  .tool-btn {
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.045);
    color: var(--text);
    border-radius: 14px;
    padding: 12px 10px;
    font-size: 12.5px;
    font-weight: 600;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 7px;
    cursor: pointer;
    transition: transform 0.12s ease, background 0.15s ease, border-color 0.15s ease;
  }
  .tool-btn:active { transform: scale(0.95); background: rgba(var(--accent-rgb), 0.18); border-color: var(--accent); }
  .tool-btn.accent {
    background: rgba(var(--accent-rgb), 0.13);
    border-color: rgba(var(--accent-rgb), 0.35);
    color: var(--accent);
  }
  .tool-btn.warn {
    background: rgba(255, 176, 32, 0.12);
    border-color: rgba(255, 176, 32, 0.35);
    color: var(--warn);
  }

  .speed-grid {
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 8px;
  }
  .speed-chip {
    padding: 10px 6px;
    border-radius: 12px;
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.04);
    color: var(--text-dim);
    font-size: 13px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    text-align: center;
    cursor: pointer;
    transition: all 0.14s ease;
  }
  .speed-chip.active {
    background: var(--accent);
    color: #050810;
    border-color: var(--accent);
    box-shadow: 0 4px 14px var(--accent-glow);
  }
  .speed-chip:active { transform: scale(0.93); }

  /* Section Titles */
  .sec-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 10px;
  }
  .sec-title {
    font-size: 11.5px;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.9px;
    color: var(--text-dim);
  }
  .sec-val {
    font-size: 12px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--accent);
  }

  /* Sync Row */
  .sync-row {
    display: grid;
    grid-template-columns: repeat(5, 1fr);
    gap: 6px;
  }
  .sync-btn {
    padding: 10px 4px;
    border-radius: 11px;
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.045);
    color: var(--text);
    font-size: 11.5px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    cursor: pointer;
  }
  .sync-btn:active { transform: scale(0.93); background: rgba(var(--accent-rgb), 0.2); }

  /* Selectable Track & Queue Lists */
  .list-stack {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .list-item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: 12px 13px;
    border-radius: 14px;
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.032);
    cursor: pointer;
    transition: transform 0.12s ease, background 0.15s ease, border-color 0.15s ease;
  }
  .list-item:active { transform: scale(0.98); }
  .list-item.active {
    background: rgba(var(--accent-rgb), 0.13);
    border-color: rgba(var(--accent-rgb), 0.45);
  }
  .list-main {
    min-width: 0;
    flex: 1;
  }
  .list-title {
    font-size: 13.5px;
    font-weight: 600;
    color: var(--text);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .list-sub {
    font-size: 11.5px;
    color: var(--text-dim);
    margin-top: 2px;
  }
  .list-badge {
    font-size: 11px;
    font-weight: 700;
    font-variant-numeric: tabular-nums;
    color: var(--text-dim);
    flex-shrink: 0;
  }
  .list-item.active .list-badge { color: var(--accent); }

  /* Segmented Control */
  .segmented {
    display: grid;
    grid-template-columns: 1fr 1fr;
    padding: 4px;
    border-radius: 14px;
    background: rgba(255,255,255,0.05);
    border: 1px solid var(--border);
    gap: 4px;
  }
  .seg-btn {
    padding: 9px;
    border-radius: 10px;
    border: none;
    background: transparent;
    color: var(--text-dim);
    font-size: 13px;
    font-weight: 700;
    cursor: pointer;
    transition: background 0.18s ease, color 0.18s ease;
  }
  .seg-btn.active {
    background: rgba(255,255,255,0.12);
    color: var(--text);
    box-shadow: 0 2px 8px rgba(0,0,0,0.3);
  }

  .search-input {
    width: 100%;
    padding: 10px 14px;
    border-radius: 12px;
    border: 1px solid var(--border);
    background: rgba(0,0,0,0.28);
    color: var(--text);
    font-size: 13.5px;
    outline: none;
  }
  .search-input:focus { border-color: rgba(var(--accent-rgb), 0.6); }

  .empty-state {
    text-align: center;
    padding: 26px 12px;
    font-size: 13px;
    color: var(--text-muted);
  }

  /* Bottom Navigation Dock */
  .bottom-nav {
    position: fixed;
    left: 50%;
    bottom: 0;
    transform: translateX(-50%);
    width: 100%;
    max-width: 520px;
    height: calc(var(--nav-h) + env(safe-area-inset-bottom));
    padding: 8px 14px calc(8px + env(safe-area-inset-bottom));
    background: rgba(10, 13, 22, 0.84);
    backdrop-filter: blur(26px) saturate(170%);
    -webkit-backdrop-filter: blur(26px) saturate(170%);
    border-top: 1px solid var(--border);
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 6px;
    z-index: 30;
  }
  .nav-item {
    position: relative;
    border: none;
    background: transparent;
    color: var(--text-muted);
    border-radius: 14px;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 4px;
    font-size: 11px;
    font-weight: 600;
    cursor: pointer;
    transition: color 0.16s ease, background 0.16s ease, transform 0.12s ease;
  }
  .nav-item:active { transform: scale(0.92); }
  .nav-item.active {
    color: var(--accent);
    background: rgba(var(--accent-rgb), 0.11);
  }
  .nav-count {
    position: absolute;
    top: 6px;
    right: 18%;
    min-width: 16px;
    height: 16px;
    padding: 0 4px;
    border-radius: 999px;
    background: var(--accent);
    color: #050810;
    font-size: 9.5px;
    font-weight: 800;
    display: none;
    align-items: center;
    justify-content: center;
  }

  /* Toast */
  .toast {
    position: fixed;
    top: calc(env(safe-area-inset-top) + 60px);
    left: 50%;
    transform: translate(-50%, -14px);
    background: rgba(16, 22, 34, 0.94);
    backdrop-filter: blur(18px);
    -webkit-backdrop-filter: blur(18px);
    border: 1px solid rgba(var(--accent-rgb), 0.45);
    color: var(--text);
    padding: 8px 16px;
    border-radius: 999px;
    font-size: 12.5px;
    font-weight: 600;
    box-shadow: 0 12px 30px rgba(0,0,0,0.55);
    opacity: 0;
    pointer-events: none;
    z-index: 80;
    transition: opacity 0.2s ease, transform 0.2s ease;
  }
  .toast.show {
    opacity: 1;
    transform: translate(-50%, 0);
  }

  /* Modals & Bottom Sheets (PIN + Speed + More) */
  .sheet-backdrop {
    position: fixed;
    inset: 0;
    background: rgba(3, 5, 10, 0.72);
    backdrop-filter: blur(10px);
    -webkit-backdrop-filter: blur(10px);
    z-index: 90;
    display: none;
    align-items: flex-end;
    justify-content: center;
  }
  .sheet-backdrop.open { display: flex; }
  .sheet-panel {
    width: 100%;
    max-width: 520px;
    background: #111623;
    border-top: 1px solid var(--border-bright);
    border-radius: 26px 26px 0 0;
    padding: 14px 20px calc(22px + env(safe-area-inset-bottom));
    box-shadow: 0 -16px 48px rgba(0,0,0,0.75);
    animation: sheetRise 0.22s cubic-bezier(0.2, 0.85, 0.25, 1);
  }
  @keyframes sheetRise {
    from { transform: translateY(100%); }
    to { transform: translateY(0); }
  }
  .sheet-handle {
    width: 40px;
    height: 4px;
    border-radius: 4px;
    background: rgba(255,255,255,0.2);
    margin: 0 auto 14px;
  }
  .sheet-title {
    font-size: 16px;
    font-weight: 700;
    text-align: center;
    margin-bottom: 14px;
  }

  /* PIN Keypad */
  .pin-dots {
    display: flex;
    justify-content: center;
    gap: 12px;
    margin: 8px 0 18px;
    min-height: 18px;
  }
  .pin-dot {
    width: 12px;
    height: 12px;
    border-radius: 50%;
    border: 1.5px solid var(--text-dim);
    transition: all 0.14s ease;
  }
  .pin-dot.filled {
    background: var(--accent);
    border-color: var(--accent);
    box-shadow: 0 0 10px var(--accent-glow);
  }
  .pin-dots.shake { animation: shakeX 0.36s ease; }
  @keyframes shakeX {
    0%, 100% { transform: translateX(0); }
    20%, 60% { transform: translateX(-8px); }
    40%, 80% { transform: translateX(8px); }
  }
  .pin-pad {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 10px;
    max-width: 300px;
    margin: 0 auto;
  }
  .pin-key {
    height: 54px;
    border-radius: 16px;
    border: 1px solid var(--border);
    background: rgba(255,255,255,0.055);
    color: var(--text);
    font-size: 20px;
    font-weight: 700;
    cursor: pointer;
    display: grid;
    place-items: center;
  }
  .pin-key:active { background: rgba(var(--accent-rgb), 0.25); transform: scale(0.94); }
  .pin-key.action { font-size: 13px; color: var(--text-dim); background: rgba(255,255,255,0.03); }
</style>
</head>
<body class="is-idle">

<div class="ambient-layer">
  <div class="orb orb-1"></div>
  <div class="orb orb-2"></div>
</div>

<div class="toast" id="toastPill">Action sent</div>

<div class="app-shell">
  <!-- Compact Floating Header -->
  <header class="topbar">
    <div class="brand-pill">
      <div class="brand-logo">
        <svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor"><path d="M8 5.14v14l11-7-11-7z"/></svg>
      </div>
      <span class="brand-name">SS Player</span>
      <span class="live-badge" id="statusBadge">
        <span class="eq-mini"><span></span><span></span><span></span></span>
        <span id="statusText">Connecting</span>
      </span>
    </div>

    <div class="topbar-actions">
      <button class="icon-pill" id="pinLockBtn" title="Remote PIN">
        <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg>
      </button>
      <button class="icon-pill" id="moreSheetBtn" title="More Tools">
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/><circle cx="5" cy="12" r="1"/></svg>
      </button>
    </div>
  </header>

  <!-- Views Container -->
  <main class="views-wrap">

    <!-- ══ VIEW 1: REMOTE ══ -->
    <section class="view active" id="view-remote">
      <div class="glass-card hero-stage" id="heroStage">
        <div class="hero-visual">
          <img class="cover-backdrop" id="coverBackdrop" alt="">
          <img class="cover-art" id="coverArtImg" alt="Album Cover">

          <div class="hero-badges">
            <span class="badge-chip" id="codecBadge" style="display:none;">HD</span>
            <span class="badge-chip accent" id="playlistBadge" style="display:none;">1 / 1</span>
          </div>

          <div class="cinema-stage">
            <div class="spectrum" id="spectrumBars">
              <span></span><span></span><span></span><span></span><span></span><span></span>
              <span></span><span></span><span></span><span></span><span></span><span></span>
              <span></span><span></span><span></span><span></span>
            </div>
            <div style="font-size:11px;font-weight:700;letter-spacing:1.2px;color:var(--text-dim);text-transform:uppercase;" id="stageModeText">Cinema Link Ready</div>
          </div>
        </div>

        <div class="media-title" id="mediaTitle">No Media Loaded</div>

        <div class="quick-meta-row">
          <button class="meta-pill" onclick="switchTab('tracks')">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"/><path d="M15.54 8.46a5 5 0 0 1 0 7.07"/></svg>
            <span id="audioTrackText">Auto</span>
          </button>
          <button class="meta-pill" onclick="switchTab('tracks')">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>
            <span id="subTrackText">Off</span>
          </button>
        </div>

        <!-- Live Subtitle Mirror -->
        <div id="subMirror" dir="auto"></div>

        <!-- Custom Precision Scrubber -->
        <div class="scrubber-wrap" id="scrubberWrap">
          <div class="scrub-tooltip" id="scrubTooltip">0:00</div>
          <div class="scrub-touch-area" id="scrubTouchArea">
            <div class="scrub-rail" id="scrubRail">
              <div class="scrub-ab-band" id="scrubAbBand"></div>
              <div class="scrub-chapters" id="scrubChapters"></div>
              <div class="scrub-fill" id="scrubFill"></div>
              <div class="scrub-thumb" id="scrubThumb"></div>
            </div>
          </div>
          <div class="time-meta">
            <span class="time-toggle" id="posText" title="Tap to toggle remaining time">0:00</span>
            <span id="abStatusChip" style="font-size:10.5px;color:var(--warn);font-weight:700;display:none;">A-B</span>
            <span id="durText">0:00</span>
          </div>
        </div>
      </div>

      <!-- Ergonomic Transport Card -->
      <div class="glass-card transport-card">
        <div class="transport-main">
          <button class="t-btn" onclick="triggerCmd('seek_rel', -10, '-10s')">
            <svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/></svg>
            <span class="t-sub">10</span>
          </button>

          <button class="t-btn" onclick="triggerCmd('prev', null, 'Previous')">
            <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M6 6h2v12H6zm3.5 6l8.5 6V6z"/></svg>
          </button>

          <button class="hero-play-btn" id="playPauseBtn" onclick="onPlayPauseTap()" aria-label="Play/Pause">
            <svg id="playPauseIcon" width="30" height="30" viewBox="0 0 24 24" fill="currentColor"><path d="M8 5v14l11-7z"/></svg>
          </button>

          <button class="t-btn" onclick="triggerCmd('next', null, 'Next')">
            <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M16 6h2v12h-2zM6 18l8.5-6L6 6z"/></svg>
          </button>

          <button class="t-btn" onclick="triggerCmd('seek_rel', 10, '+10s')">
            <svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12a9 9 0 1 1-9-9c2.52 0 4.93 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/></svg>
            <span class="t-sub">10</span>
          </button>
        </div>

        <div class="action-ribbon">
          <button class="ribbon-btn skip-pill" id="skipIntroBtn" onclick="triggerCmd('skip_intro', null, 'Skipped Intro')">
            <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polygon points="5 4 15 12 5 20 5 4"/><line x1="19" y1="5" x2="19" y2="19"/></svg>
            <span id="skipIntroLabel">Skip +85s</span>
          </button>

          <button class="ribbon-btn" id="speedOpenBtn" onclick="openSheet('speedSheet')">
            <span id="speedPillText">1.0×</span>
          </button>

          <button class="ribbon-btn" id="fsBtn" onclick="triggerCmd('fullscreen', null, 'Fullscreen Toggled')" title="Fullscreen">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M8 3H5a2 2 0 0 0-2 2v3m18 0V5a2 2 0 0 0-2-2h-3m0 18h3a2 2 0 0 0 2-2v-3M3 16v3a2 2 0 0 0 2 2h3"/></svg>
          </button>

          <button class="ribbon-btn" onclick="triggerCmd('pip', null, 'Mini Player Toggled')" title="Picture-in-Picture">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="16" rx="2"/><rect x="12" y="12" width="7" height="5" rx="1" fill="currentColor" opacity="0.5"/></svg>
          </button>
        </div>
      </div>

      <!-- Custom Gesture Volume Card (0 - 200%) -->
      <div class="glass-card vol-card">
        <button class="mute-btn" id="muteBtn" onclick="triggerCmd('mute', null, 'Mute Toggled')">
          <svg id="muteIcon" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"/><path d="M15.54 8.46a5 5 0 0 1 0 7.07"/><path d="M19.07 4.93a10 10 0 0 1 0 14.14"/></svg>
        </button>

        <div class="vol-touch-area" id="volTouchArea">
          <div class="vol-rail" id="volRail">
            <div class="vol-mid-mark" title="100%"></div>
            <div class="vol-fill" id="volFill"></div>
            <div class="vol-thumb" id="volThumb"></div>
          </div>
        </div>

        <span class="vol-readout" id="volText">100%</span>
      </div>
    </section>

    <!-- ══ VIEW 2: TOUCHPAD & STUDIO ══ -->
    <section class="view" id="view-touchpad">
      <div class="gesture-pad" id="gesturePad">
        <div class="pad-hint">
          <div class="pad-hint-title">Precision Gesture Trackpad</div>
          <div class="pad-hint-sub">
            Swipe Horizontal to Seek • Swipe Vertical for Volume<br>
            Single Tap Play/Pause • Double Tap Left/Right ±10s
          </div>
        </div>
        <div class="pad-hud" id="padHud">+10s</div>
      </div>

      <div class="glass-card">
        <div class="sec-head">
          <span class="sec-title">Frame &amp; Capture</span>
          <span class="sec-val" id="padTimeLabel">0:00</span>
        </div>
        <div class="studio-grid">
          <button class="tool-btn" onclick="triggerCmd('frame_step', -1, 'Frame -1')">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="19 20 9 12 19 4 19 20"/><line x1="5" y1="19" x2="5" y2="5"/></svg>
            Prev Frame
          </button>
          <button class="tool-btn" onclick="triggerCmd('frame_step', 1, 'Frame +1')">
            Next Frame
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="5 4 15 12 5 20 5 4"/><line x1="19" y1="5" x2="19" y2="19"/></svg>
          </button>
          <button class="tool-btn accent" onclick="triggerCmd('screenshot', null, 'Screenshot Saved')">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M23 19a2 2 0 0 1-2 2H3a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h4l2-3h6l2 3h4a2 2 0 0 1 2 2z"/><circle cx="12" cy="13" r="4"/></svg>
            Screenshot
          </button>
          <button class="tool-btn" onclick="triggerCmd('bookmark', null, 'Bookmark Added')">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M19 21l-7-5-7 5V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2z"/></svg>
            Add Bookmark
          </button>
        </div>
      </div>

      <div class="glass-card">
        <div class="sec-head">
          <span class="sec-title">A-B Repeat Loop &amp; Aspect</span>
          <span class="sec-val" id="abRangeLabel">Inactive</span>
        </div>
        <div class="studio-grid-3">
          <button class="tool-btn accent" id="abToggleBtn" onclick="triggerCmd('ab_loop', null, 'A-B Updated')">Set A / B</button>
          <button class="tool-btn warn" onclick="triggerCmd('ab_loop', 'clear', 'A-B Cleared')">Clear Loop</button>
          <button class="tool-btn" onclick="triggerCmd('aspect', null, 'Aspect Ratio Cycled')">Aspect Ratio</button>
        </div>
      </div>

      <div class="glass-card">
        <div class="sec-head">
          <span class="sec-title">Playback Speed</span>
          <span class="sec-val" id="speedStudioLabel">1.0×</span>
        </div>
        <div class="speed-grid" id="speedGridMain">
          <button class="speed-chip" data-spd="0.5" onclick="setSpeed(0.5)">0.5×</button>
          <button class="speed-chip" data-spd="0.75" onclick="setSpeed(0.75)">0.75×</button>
          <button class="speed-chip" data-spd="1" onclick="setSpeed(1)">1.0×</button>
          <button class="speed-chip" data-spd="1.25" onclick="setSpeed(1.25)">1.25×</button>
          <button class="speed-chip" data-spd="1.5" onclick="setSpeed(1.5)">1.5×</button>
          <button class="speed-chip" data-spd="1.75" onclick="setSpeed(1.75)">1.75×</button>
          <button class="speed-chip" data-spd="2" onclick="setSpeed(2)">2.0×</button>
          <button class="speed-chip" data-spd="3" onclick="setSpeed(3)">3.0×</button>
        </div>
      </div>
    </section>

    <!-- ══ VIEW 3: TRACKS & SYNC ══ -->
    <section class="view" id="view-tracks">
      <div class="glass-card">
        <div class="sec-head">
          <span class="sec-title">Subtitle Timing Sync</span>
          <span class="sec-val" id="subDelayVal">0 ms</span>
        </div>
        <div class="sync-row">
          <button class="sync-btn" onclick="triggerCmd('sub_delay', -0.5, 'Sub -500ms')">-0.5s</button>
          <button class="sync-btn" onclick="triggerCmd('sub_delay', -0.1, 'Sub -100ms')">-0.1s</button>
          <button class="sync-btn" onclick="triggerCmd('sub_delay', 'reset', 'Sub Sync Reset')">Reset</button>
          <button class="sync-btn" onclick="triggerCmd('sub_delay', 0.1, 'Sub +100ms')">+0.1s</button>
          <button class="sync-btn" onclick="triggerCmd('sub_delay', 0.5, 'Sub +500ms')">+0.5s</button>
        </div>

        <div class="sec-head" style="margin-top:16px;">
          <span class="sec-title">Audio Delay Sync</span>
          <span class="sec-val" id="audioDelayVal">0 ms</span>
        </div>
        <div class="studio-grid-3">
          <button class="sync-btn" onclick="triggerCmd('audio_delay', -0.1, 'Audio -100ms')">-100 ms</button>
          <button class="sync-btn" onclick="triggerCmd('audio_delay', 'reset', 'Audio Sync Reset')">Reset (0)</button>
          <button class="sync-btn" onclick="triggerCmd('audio_delay', 0.1, 'Audio +100ms')">+100 ms</button>
        </div>
      </div>

      <div class="glass-card">
        <div class="sec-head">
          <span class="sec-title">Audio Tracks</span>
          <button class="meta-pill" style="padding:4px 10px;" onclick="loadDetails(true)">Refresh</button>
        </div>
        <div class="list-stack" id="audioTrackList">
          <div class="empty-state">No audio tracks loaded yet</div>
        </div>
      </div>

      <div class="glass-card">
        <div class="sec-head">
          <span class="sec-title">Subtitle Tracks</span>
        </div>
        <div class="list-stack" id="subTrackList">
          <div class="empty-state">No subtitle tracks loaded yet</div>
        </div>
      </div>
    </section>

    <!-- ══ VIEW 4: QUEUE & CHAPTERS ══ -->
    <section class="view" id="view-queue">
      <div class="glass-card" style="padding:12px 14px; display:flex; flex-direction:column; gap:10px;">
        <div class="segmented">
          <button class="seg-btn active" id="segPlaylistBtn" onclick="setQueueSubMode('playlist')">Playlist (<span id="plCountLabel">0</span>)</button>
          <button class="seg-btn" id="segChaptersBtn" onclick="setQueueSubMode('chapters')">Chapters (<span id="chapCountLabel">0</span>)</button>
        </div>

        <div id="playlistToolbar" style="display:flex; gap:8px; align-items:center;">
          <button class="ribbon-btn" id="shuffleBtn" style="padding:0 12px; height:40px; white-space:nowrap; flex-shrink:0;" onclick="triggerCmd('shuffle', null, 'Shuffle Toggled')">Shuffle</button>
          <button class="ribbon-btn" id="repeatBtn" style="padding:0 12px; height:40px; white-space:nowrap; flex-shrink:0;" onclick="triggerCmd('repeat', null, 'Repeat Cycled')">Repeat: Off</button>
          <input class="search-input" id="queueSearchBox" type="search" placeholder="Filter..." oninput="renderQueueList()" style="padding:0 12px; height:40px; min-width:0; flex:1;">
        </div>
      </div>

      <div class="glass-card">
        <div class="list-stack" id="queueListContainer">
          <div class="empty-state">Queue is empty</div>
        </div>
      </div>
    </section>

  </main>
</div>

<!-- Bottom Thumb Navigation Dock -->
<nav class="bottom-nav">
  <button class="nav-item active" data-tab="remote" onclick="switchTab('remote')">
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="10"/><polygon points="10 8 16 12 10 16 10 8" fill="currentColor" stroke="none"/></svg>
    <span>Remote</span>
  </button>
  <button class="nav-item" data-tab="touchpad" onclick="switchTab('touchpad')">
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="16" rx="3"/><path d="M12 16v.01"/><path d="M8 9l4-3 4 3"/></svg>
    <span>Touchpad</span>
  </button>
  <button class="nav-item" data-tab="tracks" onclick="switchTab('tracks')">
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 18v-6a9 9 0 0 1 18 0v6"/><path d="M21 19a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3zM3 19a2 2 0 0 0 2 2h1a2 2 0 0 0 2-2v-3a2 2 0 0 0-2-2H3z"/></svg>
    <span>Tracks</span>
  </button>
  <button class="nav-item" data-tab="queue" onclick="switchTab('queue')">
    <span class="nav-count" id="navQueueBadge">0</span>
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><line x1="8" y1="6" x2="21" y2="6"/><line x1="8" y1="12" x2="21" y2="12"/><line x1="8" y1="18" x2="21" y2="18"/><line x1="3" y1="6" x2="3.01" y2="6"/><line x1="3" y1="12" x2="3.01" y2="12"/><line x1="3" y1="18" x2="3.01" y2="18"/></svg>
    <span>Queue</span>
  </button>
</nav>

<!-- Speed Selector Bottom Sheet -->
<div class="sheet-backdrop" id="speedSheet" onclick="closeSheetOnBackdrop(event, 'speedSheet')">
  <div class="sheet-panel">
    <div class="sheet-handle"></div>
    <div class="sheet-title">Playback Speed</div>
    <div class="speed-grid" id="speedGridSheet" style="margin-bottom:8px;">
      <button class="speed-chip" data-spd="0.5" onclick="setSpeed(0.5); closeSheet('speedSheet')">0.5×</button>
      <button class="speed-chip" data-spd="0.75" onclick="setSpeed(0.75); closeSheet('speedSheet')">0.75×</button>
      <button class="speed-chip" data-spd="1" onclick="setSpeed(1); closeSheet('speedSheet')">1.0×</button>
      <button class="speed-chip" data-spd="1.25" onclick="setSpeed(1.25); closeSheet('speedSheet')">1.25×</button>
      <button class="speed-chip" data-spd="1.5" onclick="setSpeed(1.5); closeSheet('speedSheet')">1.5×</button>
      <button class="speed-chip" data-spd="1.75" onclick="setSpeed(1.75); closeSheet('speedSheet')">1.75×</button>
      <button class="speed-chip" data-spd="2" onclick="setSpeed(2); closeSheet('speedSheet')">2.0×</button>
      <button class="speed-chip" data-spd="3" onclick="setSpeed(3); closeSheet('speedSheet')">3.0×</button>
    </div>
  </div>
</div>

<!-- More Tools Bottom Sheet -->
<div class="sheet-backdrop" id="moreSheet" onclick="closeSheetOnBackdrop(event, 'moreSheet')">
  <div class="sheet-panel">
    <div class="sheet-handle"></div>
    <div class="sheet-title">Studio Quick Actions</div>
    <div class="studio-grid" style="margin-bottom:10px;">
      <button class="tool-btn accent" onclick="triggerCmd('screenshot', null, 'Screenshot Saved'); closeSheet('moreSheet')">Screenshot</button>
      <button class="tool-btn" onclick="triggerCmd('bookmark', null, 'Bookmark Added'); closeSheet('moreSheet')">Add Bookmark</button>
      <button class="tool-btn" onclick="triggerCmd('fullscreen', null, 'Fullscreen Toggled'); closeSheet('moreSheet')">Fullscreen</button>
      <button class="tool-btn" onclick="triggerCmd('pip', null, 'Mini Player Toggled'); closeSheet('moreSheet')">Mini Player</button>
      <button class="tool-btn" onclick="triggerCmd('aspect', null, 'Aspect Ratio Cycled'); closeSheet('moreSheet')">Cycle Aspect</button>
      <button class="tool-btn warn" onclick="triggerCmd('stop', null, 'Playback Stopped'); closeSheet('moreSheet')">Stop Media</button>
    </div>
  </div>
</div>

<!-- Modern PIN Keypad Bottom Sheet (Replaces window.prompt) -->
<div class="sheet-backdrop" id="pinSheet" onclick="closeSheetOnBackdrop(event, 'pinSheet')">
  <div class="sheet-panel">
    <div class="sheet-handle"></div>
    <div class="sheet-title" id="pinSheetTitle">Enter Remote PIN</div>
    <div class="pin-dots" id="pinDots"></div>
    <div class="pin-pad">
      <button class="pin-key" onclick="pinAppend('1')">1</button>
      <button class="pin-key" onclick="pinAppend('2')">2</button>
      <button class="pin-key" onclick="pinAppend('3')">3</button>
      <button class="pin-key" onclick="pinAppend('4')">4</button>
      <button class="pin-key" onclick="pinAppend('5')">5</button>
      <button class="pin-key" onclick="pinAppend('6')">6</button>
      <button class="pin-key" onclick="pinAppend('7')">7</button>
      <button class="pin-key" onclick="pinAppend('8')">8</button>
      <button class="pin-key" onclick="pinAppend('9')">9</button>
      <button class="pin-key action" onclick="pinClear()">Clear</button>
      <button class="pin-key" onclick="pinAppend('0')">0</button>
      <button class="pin-key action" onclick="pinBackspace()">Back</button>
    </div>
  </div>
</div>

<script>
  // ─── State ──────────────────────────────────────────────────────
  let savedPin = localStorage.getItem('ssplayer_pin') || '';
  let pinBuffer = '';
  let pendingRetry = null;
  let activeTab = 'remote';
  let queueSubMode = 'playlist';
  let showRemaining = false;

  let lastStatus = { pos: 0, dur: 0, paused: true, volume: 100, speed: 1, muted: false };
  let cachedDetails = { audioTracks: [], subTracks: [], chapters: [], playlist: [] };
  let lastTrackSignature = '';
  let isPollingStatus = false;
  let isScrubbing = false;
  let isDraggingVol = false;
  let volSendTimer = null;
  let toastTimer = null;

  const SVG_PLAY = '<svg width="30" height="30" viewBox="0 0 24 24" fill="currentColor"><path d="M8 5v14l11-7z"/></svg>';
  const SVG_PAUSE = '<svg width="30" height="30" viewBox="0 0 24 24" fill="currentColor"><rect x="6" y="5" width="4" height="14" rx="1.2"/><rect x="14" y="5" width="4" height="14" rx="1.2"/></svg>';
  const SVG_VOL_ON = '<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"/><path d="M15.54 8.46a5 5 0 0 1 0 7.07"/><path d="M19.07 4.93a10 10 0 0 1 0 14.14"/></svg>';
  const SVG_VOL_MUTE = '<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"/><line x1="23" y1="9" x2="17" y2="15"/><line x1="17" y1="9" x2="23" y2="15"/></svg>';

  const SVG_LOCKED = '<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg>';
  const SVG_UNLOCKED = '<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 9.9-1"/></svg>';

  function setLockState(state) {
    const btn = document.getElementById('pinLockBtn');
    btn.classList.toggle('locked', state === 'locked');
    btn.classList.toggle('unlocked', state === 'unlocked');
    btn.innerHTML = state === 'unlocked' ? SVG_UNLOCKED : SVG_LOCKED;
  }

  function haptic(ms = 10) {
    try { if (navigator.vibrate) navigator.vibrate(ms); } catch {}
  }

  function showToast(msg) {
    if (!msg) return;
    const el = document.getElementById('toastPill');
    el.textContent = msg;
    el.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.remove('show'), 1800);
  }

  function formatTime(sec) {
    if (!sec || sec < 0 || !isFinite(sec)) sec = 0;
    const total = Math.floor(sec);
    const h = Math.floor(total / 3600);
    const m = Math.floor((total % 3600) / 60);
    const s = total % 60;
    const mm = h > 0 ? String(m).padStart(2, '0') : String(m);
    const ss = String(s).padStart(2, '0');
    return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
  }

  // ─── Tabs & Sheets ──────────────────────────────────────────────
  function switchTab(tab) {
    activeTab = tab;
    haptic(8);
    document.querySelectorAll('.view').forEach(v => v.classList.remove('active'));
    document.getElementById(`view-${tab}`).classList.add('active');
    document.querySelectorAll('.nav-item').forEach(n => n.classList.toggle('active', n.dataset.tab === tab));
    if (tab === 'tracks' || tab === 'queue') loadDetails(true);
  }

  function openSheet(id) {
    haptic(8);
    document.getElementById(id).classList.add('open');
  }
  function closeSheet(id) {
    document.getElementById(id).classList.remove('open');
  }
  function closeSheetOnBackdrop(e, id) {
    if (e.target.id === id) closeSheet(id);
  }

  document.getElementById('moreSheetBtn').addEventListener('click', () => openSheet('moreSheet'));
  document.getElementById('pinLockBtn').addEventListener('click', () => openPinSheet(null));
  document.getElementById('posText').addEventListener('click', () => {
    showRemaining = !showRemaining;
    haptic(6);
    renderTimeTexts(lastStatus.pos || 0, lastStatus.dur || 0);
  });

  // ─── PIN Keypad Logic ───────────────────────────────────────────
  function openPinSheet(retryFn) {
    pendingRetry = retryFn || null;
    pinBuffer = '';
    document.getElementById('pinSheetTitle').textContent = retryFn ? 'PIN Required to Control' : 'Set / Unlock Remote PIN';
    renderPinDots();
    openSheet('pinSheet');
  }

  function renderPinDots() {
    const wrap = document.getElementById('pinDots');
    const targetLen = Math.max(4, pinBuffer.length);
    let html = '';
    for (let i = 0; i < targetLen; i++) {
      html += `<span class="pin-dot ${i < pinBuffer.length ? 'filled' : ''}"></span>`;
    }
    wrap.innerHTML = html;
  }

  let pinFailTimer = null;

  function pinAppend(digit) {
    haptic(10);
    if (pinBuffer.length >= 8) return;
    clearTimeout(pinFailTimer);
    pinBuffer += digit;
    renderPinDots();
    if (pinBuffer.length >= 4) {
      verifyPin(pinBuffer);
    }
  }
  function pinClear() {
    haptic(8);
    clearTimeout(pinFailTimer);
    pinBuffer = '';
    renderPinDots();
  }
  function pinBackspace() {
    haptic(8);
    clearTimeout(pinFailTimer);
    pinBuffer = pinBuffer.slice(0, -1);
    renderPinDots();
  }

  function triggerPinReject() {
    const dots = document.getElementById('pinDots');
    const title = document.getElementById('pinSheetTitle');
    title.textContent = 'Incorrect PIN — Try Again';
    title.style.color = 'var(--danger)';
    dots.classList.remove('shake');
    void dots.offsetWidth;
    dots.classList.add('shake');
    haptic(35);
    pinBuffer = '';
    setTimeout(() => {
      renderPinDots();
      title.style.color = '';
    }, 320);
  }

  async function verifyPin(candidate) {
    try {
      const res = await fetch(`/api/auth?pin=${encodeURIComponent(candidate)}`);
      if (candidate !== pinBuffer) return;
      if (res.ok) {
        clearTimeout(pinFailTimer);
        savedPin = candidate;
        localStorage.setItem('ssplayer_pin', savedPin);
        setLockState('unlocked');
        document.getElementById('pinSheetTitle').style.color = '';
        closeSheet('pinSheet');
        showToast('Remote Unlocked');
        const retry = pendingRetry;
        pendingRetry = null;
        if (retry) await retry();
        loadDetails(true);
      } else {
        const delayMs = candidate.length >= 6 ? 120 : 520;
        clearTimeout(pinFailTimer);
        pinFailTimer = setTimeout(() => {
          if (pinBuffer === candidate) triggerPinReject();
        }, delayMs);
      }
    } catch {}
  }

  // ─── Commands ───────────────────────────────────────────────────
  async function sendCmd(cmd, val) {
    try {
      let url = `/api/command?cmd=${encodeURIComponent(cmd)}`;
      if (val !== undefined && val !== null) url += `&val=${encodeURIComponent(val)}`;
      if (savedPin) url += `&pin=${encodeURIComponent(savedPin)}`;
      const res = await fetch(url);
      if (res.status === 401) {
        setLockState('locked');
        openPinSheet(() => sendCmd(cmd, val));
        return false;
      }
      setTimeout(pollStatus, 80);
      return true;
    } catch {
      return false;
    }
  }

  function triggerCmd(cmd, val, toastMsg) {
    haptic(12);
    if (toastMsg) showToast(toastMsg);
    sendCmd(cmd, val);
  }

  function onPlayPauseTap() {
    haptic(15);
    const willPlay = !!lastStatus.paused;
    lastStatus.paused = !willPlay;
    updatePlayVisual(lastStatus.paused);
    sendCmd('play_pause');
  }

  function setSpeed(spd) {
    haptic(10);
    showToast(`Speed: ${spd}×`);
    updateSpeedChips(spd);
    sendCmd('speed', spd);
  }

  // ─── Accent Sync ────────────────────────────────────────────────
  function applyAccentHex(hex) {
    if (!hex || typeof hex !== 'string') return;
    let c = hex.trim().replace('#', '');
    if (c.length === 8) c = c.slice(2);
    if (!/^[0-9a-fA-F]{6}$/.test(c)) return;
    const r = parseInt(c.slice(0, 2), 16);
    const g = parseInt(c.slice(2, 4), 16);
    const b = parseInt(c.slice(4, 6), 16);
    const root = document.documentElement.style;
    root.setProperty('--accent', `#${c}`);
    root.setProperty('--accent-rgb', `${r}, ${g}, ${b}`);
    root.setProperty('--accent-glow', `rgba(${r}, ${g}, ${b}, 0.36)`);
  }

  // ─── Custom Touch Scrubber ──────────────────────────────────────
  const scrubberWrap = document.getElementById('scrubberWrap');
  const scrubTouch = document.getElementById('scrubTouchArea');
  const scrubTooltip = document.getElementById('scrubTooltip');

  function getRatioFromEvent(el, clientX) {
    const rect = el.getBoundingClientRect();
    if (!rect.width) return 0;
    return Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
  }

  let pendingSeekSec = 0;
  function updateScrubVisual(sec, dur) {
    const pct = dur > 0 ? Math.max(0, Math.min(100, (sec / dur) * 100)) : 0;
    document.getElementById('scrubFill').style.width = `${pct}%`;
    document.getElementById('scrubThumb').style.left = `${pct}%`;
    renderTimeTexts(sec, dur);
  }

  function renderTimeTexts(pos, dur) {
    const posEl = document.getElementById('posText');
    if (showRemaining && dur > 0) {
      posEl.textContent = '-' + formatTime(Math.max(0, dur - pos));
    } else {
      posEl.textContent = formatTime(pos);
    }
    document.getElementById('durText').textContent = formatTime(dur);
    document.getElementById('padTimeLabel').textContent = `${formatTime(pos)} / ${formatTime(dur)}`;
  }

  scrubTouch.addEventListener('pointerdown', (e) => {
    const dur = lastStatus.dur || 0;
    if (dur <= 0) return;
    isScrubbing = true;
    scrubTouch.setPointerCapture(e.pointerId);
    scrubberWrap.classList.add('scrubbing');
    onScrubMove(e);
  });

  function onScrubMove(e) {
    const dur = lastStatus.dur || 0;
    const ratio = getRatioFromEvent(document.getElementById('scrubRail'), e.clientX);
    pendingSeekSec = ratio * dur;
    updateScrubVisual(pendingSeekSec, dur);
    const delta = Math.round(pendingSeekSec - (lastStatus.pos || 0));
    const sign = delta >= 0 ? '+' : '';
    scrubTooltip.textContent = `${formatTime(pendingSeekSec)} (${sign}${delta}s)`;
    scrubTooltip.style.left = `${Math.max(12, Math.min(88, ratio * 100))}%`;
  }

  scrubTouch.addEventListener('pointermove', (e) => { if (isScrubbing) onScrubMove(e); });
  scrubTouch.addEventListener('pointerup', () => {
    if (!isScrubbing) return;
    isScrubbing = false;
    scrubberWrap.classList.remove('scrubbing');
    lastStatus.pos = pendingSeekSec;
    haptic(10);
    sendCmd('seek', pendingSeekSec.toFixed(2));
  });
  scrubTouch.addEventListener('pointercancel', () => {
    isScrubbing = false;
    scrubberWrap.classList.remove('scrubbing');
  });

  // ─── Custom Gesture Volume Bar ──────────────────────────────────
  const volTouch = document.getElementById('volTouchArea');
  let pendingVol = 100;

  function updateVolVisual(v) {
    v = Math.max(0, Math.min(200, Math.round(v)));
    const pct = v / 2;
    const fill = document.getElementById('volFill');
    fill.style.width = `${pct}%`;
    fill.classList.toggle('boost', v > 100);
    document.getElementById('volThumb').style.left = `${pct}%`;
    const readout = document.getElementById('volText');
    readout.textContent = `${v}%`;
    readout.classList.toggle('boost', v > 100);
  }

  volTouch.addEventListener('pointerdown', (e) => {
    isDraggingVol = true;
    volTouch.setPointerCapture(e.pointerId);
    onVolMove(e);
  });
  function onVolMove(e) {
    const ratio = getRatioFromEvent(document.getElementById('volRail'), e.clientX);
    pendingVol = Math.round(ratio * 200);
    updateVolVisual(pendingVol);
    if (!volSendTimer) {
      volSendTimer = setTimeout(() => {
        volSendTimer = null;
        sendCmd('volume', pendingVol);
      }, 65);
    }
  }
  volTouch.addEventListener('pointermove', (e) => { if (isDraggingVol) onVolMove(e); });
  volTouch.addEventListener('pointerup', () => {
    if (!isDraggingVol) return;
    isDraggingVol = false;
    clearTimeout(volSendTimer);
    volSendTimer = null;
    lastStatus.volume = pendingVol;
    sendCmd('volume', pendingVol);
  });

  // ─── Couch Gesture Trackpad ─────────────────────────────────────
  const padEl = document.getElementById('gesturePad');
  const padHud = document.getElementById('padHud');
  let padStart = null;
  let padAxis = null; // 'x' or 'y'
  let padAccDelta = 0;
  let lastTapTime = 0;
  let tapTimeout = null;
  let padStartVol = 100;

  padEl.addEventListener('pointerdown', (e) => {
    padEl.setPointerCapture(e.pointerId);
    const rect = padEl.getBoundingClientRect();
    padEl.style.setProperty('--px', `${((e.clientX - rect.left) / rect.width) * 100}%`);
    padEl.style.setProperty('--py', `${((e.clientY - rect.top) / rect.height) * 100}%`);
    padStart = { x: e.clientX, y: e.clientY, time: Date.now() };
    padAxis = null;
    padAccDelta = 0;
    padStartVol = lastStatus.volume ?? 100;
  });

  padEl.addEventListener('pointermove', (e) => {
    if (!padStart) return;
    const rect = padEl.getBoundingClientRect();
    padEl.style.setProperty('--px', `${((e.clientX - rect.left) / rect.width) * 100}%`);
    padEl.style.setProperty('--py', `${((e.clientY - rect.top) / rect.height) * 100}%`);

    const dx = e.clientX - padStart.x;
    const dy = e.clientY - padStart.y;
    if (!padAxis && (Math.abs(dx) > 14 || Math.abs(dy) > 14)) {
      padAxis = Math.abs(dx) >= Math.abs(dy) ? 'x' : 'y';
      padEl.classList.add('active-hud');
    }
    if (padAxis === 'x') {
      padAccDelta = Math.round(dx * 0.25);
      padHud.textContent = `⇄ ${padAccDelta >= 0 ? '+' : ''}${padAccDelta}s`;
    } else if (padAxis === 'y') {
      const volDelta = Math.round(-dy * 0.45);
      const nextVol = Math.max(0, Math.min(200, padStartVol + volDelta));
      padAccDelta = nextVol;
      padHud.textContent = `Volume ${nextVol}%`;
    }
  });

  padEl.addEventListener('pointerup', (e) => {
    if (!padStart) return;
    const rect = padEl.getBoundingClientRect();
    const relX = (e.clientX - rect.left) / rect.width;

    if (padAxis === 'x' && padAccDelta !== 0) {
      haptic(12);
      sendCmd('seek_rel', padAccDelta);
      showToast(`Seek ${padAccDelta >= 0 ? '+' : ''}${padAccDelta}s`);
    } else if (padAxis === 'y') {
      haptic(12);
      lastStatus.volume = padAccDelta;
      updateVolVisual(padAccDelta);
      sendCmd('volume', padAccDelta);
    } else if (!padAxis) {
      // Tap or Double-Tap
      const ripple = document.createElement('span');
      ripple.className = 'pad-ripple';
      ripple.style.left = `${e.clientX - rect.left}px`;
      ripple.style.top = `${e.clientY - rect.top}px`;
      padEl.appendChild(ripple);
      setTimeout(() => ripple.remove(), 550);

      const now = Date.now();
      if (now - lastTapTime < 270) {
        clearTimeout(tapTimeout);
        lastTapTime = 0;
        const jump = relX < 0.5 ? -10 : 10;
        haptic(14);
        padEl.classList.add('active-hud');
        padHud.textContent = `${jump > 0 ? '+' : ''}${jump}s`;
        setTimeout(() => padEl.classList.remove('active-hud'), 420);
        sendCmd('seek_rel', jump);
      } else {
        lastTapTime = now;
        tapTimeout = setTimeout(() => {
          onPlayPauseTap();
          padEl.classList.add('active-hud');
          padHud.textContent = lastStatus.paused ? 'Paused' : 'Playing';
          setTimeout(() => padEl.classList.remove('active-hud'), 360);
        }, 270);
      }
    }

    padStart = null;
    if (padAxis) setTimeout(() => padEl.classList.remove('active-hud'), 320);
    padAxis = null;
  });

  // ─── Status & Details Sync ──────────────────────────────────────
  function updatePlayVisual(paused) {
    const showPlay = !!paused || lastStatus.mediaType === 'idle';
    document.getElementById('playPauseIcon').innerHTML = showPlay ? SVG_PLAY : SVG_PAUSE;
    document.body.classList.toggle('is-playing', !paused && lastStatus.mediaType !== 'idle');
    document.body.classList.toggle('is-paused', !!paused && lastStatus.mediaType !== 'idle');
    document.body.classList.toggle('is-idle', lastStatus.mediaType === 'idle');
    document.body.classList.remove('is-offline');
  }

  function updateSpeedChips(spd) {
    const val = Number(spd) || 1;
    const txt = `${Number.isInteger(val) ? val.toFixed(1) : val}×`;
    document.getElementById('speedPillText').textContent = txt;
    document.getElementById('speedStudioLabel').textContent = txt;
    document.querySelectorAll('.speed-chip').forEach(btn => {
      const s = parseFloat(btn.dataset.spd);
      btn.classList.toggle('active', Math.abs(s - val) < 0.03);
    });
  }

  function renderTimelineMarkers() {
    const dur = lastStatus.dur || 0;
    const abBand = document.getElementById('scrubAbBand');
    const abChip = document.getElementById('abStatusChip');
    const abRangeLbl = document.getElementById('abRangeLabel');

    if (dur > 0 && lastStatus.abA >= 0 && lastStatus.abB > lastStatus.abA) {
      const leftPct = Math.max(0, Math.min(100, (lastStatus.abA / dur) * 100));
      const rightPct = Math.max(0, Math.min(100, (lastStatus.abB / dur) * 100));
      abBand.style.display = 'block';
      abBand.style.left = `${leftPct}%`;
      abBand.style.width = `${Math.max(1, rightPct - leftPct)}%`;
      abChip.style.display = 'inline';
      abChip.textContent = `A-B ${formatTime(lastStatus.abA)}-${formatTime(lastStatus.abB)}`;
      abRangeLbl.textContent = `${formatTime(lastStatus.abA)} → ${formatTime(lastStatus.abB)}`;
    } else if (lastStatus.abA >= 0) {
      abBand.style.display = 'none';
      abChip.style.display = 'inline';
      abChip.textContent = `A ${formatTime(lastStatus.abA)}`;
      abRangeLbl.textContent = `Point A: ${formatTime(lastStatus.abA)}`;
    } else {
      abBand.style.display = 'none';
      abChip.style.display = 'none';
      abRangeLbl.textContent = 'Inactive';
    }

    const chapWrap = document.getElementById('scrubChapters');
    const chapters = cachedDetails.chapters || [];
    if (dur <= 0 || chapters.length === 0) {
      chapWrap.innerHTML = '';
      return;
    }
    let html = '';
    for (const ch of chapters) {
      if (ch.time > 0 && ch.time < dur) {
        const pct = (ch.time / dur) * 100;
        html += `<span class="scrub-chap-tick" style="left:${pct}%"></span>`;
      }
    }
    chapWrap.innerHTML = html;
  }

  async function pollStatus() {
    if (isPollingStatus) return;
    isPollingStatus = true;
    try {
      const res = await fetch('/api/status');
      if (!res.ok) throw new Error();
      const data = await res.json();
      lastStatus = data;

      if (data.accent) applyAccentHex(data.accent);

      const titleText = data.title || 'No Media Loaded';
      document.getElementById('mediaTitle').textContent = titleText;
      document.getElementById('audioTrackText').textContent = data.audioTrack || 'Auto';
      document.getElementById('subTrackText').textContent = data.subTrack || 'Off';

      // Status Badge
      const badge = document.getElementById('statusBadge');
      const stText = document.getElementById('statusText');
      if (data.mediaType === 'idle') {
        badge.className = 'live-badge';
        stText.textContent = 'Ready';
      } else if (data.paused) {
        badge.className = 'live-badge paused';
        stText.textContent = 'Paused';
      } else {
        badge.className = 'live-badge playing';
        stText.textContent = 'Playing';
      }

      updatePlayVisual(!!data.paused);

      // Hero Stage Mode & Cover Art
      const heroStage = document.getElementById('heroStage');
      const modeLbl = document.getElementById('stageModeText');
      if (data.hasCover) {
        heroStage.classList.add('has-cover');
        const coverSig = `${titleText}`;
        if (heroStage.dataset.coverSig !== coverSig) {
          heroStage.dataset.coverSig = coverSig;
          const url = `/api/cover?t=${encodeURIComponent(coverSig)}_${Date.now()}`;
          document.getElementById('coverArtImg').src = url;
          document.getElementById('coverBackdrop').src = url;
        }
      } else {
        heroStage.classList.remove('has-cover');
      }
      modeLbl.textContent = data.mediaType === 'audio' ? 'Studio Audio Mode' : (data.mediaType === 'video' ? 'Cinema Playback Active' : 'Cinema Link Ready');

      // Format/Playlist Badges
      const codecBadge = document.getElementById('codecBadge');
      const metaBadgeStr = [data.resolution, data.codec].filter(Boolean).join(' • ');
      if (metaBadgeStr) {
        codecBadge.style.display = 'inline-block';
        codecBadge.textContent = metaBadgeStr;
      } else {
        codecBadge.style.display = 'none';
      }

      const plBadge = document.getElementById('playlistBadge');
      const navPlBadge = document.getElementById('navQueueBadge');
      if (data.playlistCount > 0) {
        plBadge.style.display = 'inline-block';
        plBadge.textContent = `${Math.max(1, (data.playlistIndex ?? 0) + 1)} / ${data.playlistCount}`;
        navPlBadge.style.display = 'flex';
        navPlBadge.textContent = data.playlistCount > 99 ? '99+' : data.playlistCount;
      } else {
        plBadge.style.display = 'none';
        navPlBadge.style.display = 'none';
      }

      // Subtitle Mirror
      const subMirror = document.getElementById('subMirror');
      if (data.subText && data.subText.trim()) {
        subMirror.style.display = 'block';
        subMirror.textContent = data.subText.trim();
      } else {
        subMirror.style.display = 'none';
      }

      if (!isScrubbing) {
        updateScrubVisual(data.pos || 0, data.dur || 0);
      }

      if (!isDraggingVol) {
        updateVolVisual(data.volume ?? 100);
      }

      const muteBtn = document.getElementById('muteBtn');
      muteBtn.classList.toggle('muted', !!data.muted);
      document.getElementById('muteIcon').innerHTML = data.muted ? SVG_VOL_MUTE : SVG_VOL_ON;

      if (data.skipIntroSec) {
        document.getElementById('skipIntroLabel').textContent = `Skip +${data.skipIntroSec}s`;
      }
      if (data.speed) updateSpeedChips(data.speed);

      // Delay labels & Queue buttons
      const subD = data.subDelay ?? 0;
      const audD = Math.round((data.audioDelay ?? 0) * 1000);
      document.getElementById('subDelayVal').textContent = `${subD >= 0 && subD > 0 ? '+' : ''}${subD.toFixed(2)} s`;
      document.getElementById('audioDelayVal').textContent = `${audD > 0 ? '+' : ''}${audD} ms`;
      document.getElementById('shuffleBtn').classList.toggle('active', !!data.shuffle);
      const repBtn = document.getElementById('repeatBtn');
      repBtn.classList.toggle('active', data.repeat && data.repeat !== 'Off');
      repBtn.textContent = `Repeat: ${data.repeat || 'Off'}`;
      document.getElementById('fsBtn').classList.toggle('active', !!data.fullscreen);

      renderTimelineMarkers();

      // Reload details automatically when track changes
      const sig = `${titleText}|${data.playlistIndex}|${data.playlistCount}|${data.audioTrack}|${data.subTrack}`;
      if (sig !== lastTrackSignature) {
        lastTrackSignature = sig;
        loadDetails(false);
      }
    } catch {
      document.body.classList.remove('is-playing', 'is-paused');
      document.body.classList.add('is-offline');
      const badge = document.getElementById('statusBadge');
      badge.className = 'live-badge offline';
      document.getElementById('statusText').textContent = 'Offline';
    } finally {
      isPollingStatus = false;
    }
  }

  async function loadDetails(openPinOnFail) {
    try {
      let url = '/api/details';
      if (savedPin) url += `?pin=${encodeURIComponent(savedPin)}`;
      const res = await fetch(url);
      if (res.status === 401) {
        setLockState('locked');
        if (openPinOnFail) openPinSheet(() => loadDetails(false));
        return;
      }
      if (!res.ok) return;
      cachedDetails = await res.json();
      renderTrackLists();
      renderQueueList();
      renderTimelineMarkers();
    } catch {}
  }

  function escapeHtml(s) {
    return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function renderTrackLists() {
    const aWrap = document.getElementById('audioTrackList');
    const sWrap = document.getElementById('subTrackList');
    const audio = cachedDetails.audioTracks || [];
    const subs = cachedDetails.subTracks || [];

    if (audio.length === 0) {
      aWrap.innerHTML = '<div class="empty-state">No audio tracks in current media</div>';
    } else {
      aWrap.innerHTML = audio.map(t => {
        const name = t.title || (t.lang ? t.lang.toUpperCase() : `Audio Track #${t.id}`);
        const sub = [t.lang ? t.lang.toUpperCase() : null, t.codec, t.external ? 'External' : null].filter(Boolean).join(' • ') || `Stream #${t.id}`;
        return `<div class="list-item ${t.selected ? 'active' : ''}" onclick="triggerCmd('select_audio', ${t.id}, 'Audio Switched')">
          <div class="list-main">
            <div class="list-title">${escapeHtml(name)}</div>
            <div class="list-sub">${escapeHtml(sub)}</div>
          </div>
          <span class="list-badge">${t.selected ? 'ACTIVE' : '#' + t.id}</span>
        </div>`;
      }).join('');
    }

    const anySubSelected = subs.some(t => t.selected);
    let subHtml = `<div class="list-item ${!anySubSelected ? 'active' : ''}" onclick="triggerCmd('select_sub', 0, 'Subtitles Off')">
      <div class="list-main">
        <div class="list-title">Disable Subtitles</div>
        <div class="list-sub">Turn off active subtitle track</div>
      </div>
      <span class="list-badge">${!anySubSelected ? 'ACTIVE' : 'OFF'}</span>
    </div>`;

    subHtml += subs.map(t => {
      const name = t.title || (t.lang ? t.lang.toUpperCase() : `Subtitle #${t.id}`);
      const sub = [t.lang ? t.lang.toUpperCase() : null, t.codec, t.external ? 'External File' : null].filter(Boolean).join(' • ') || `Stream #${t.id}`;
      return `<div class="list-item ${t.selected ? 'active' : ''}" onclick="triggerCmd('select_sub', ${t.id}, 'Subtitle Switched')">
        <div class="list-main">
          <div class="list-title">${escapeHtml(name)}</div>
          <div class="list-sub">${escapeHtml(sub)}</div>
        </div>
        <span class="list-badge">${t.selected ? 'ACTIVE' : '#' + t.id}</span>
      </div>`;
    }).join('');

    sWrap.innerHTML = subHtml;
  }

  function setQueueSubMode(mode) {
    queueSubMode = mode;
    haptic(6);
    document.getElementById('segPlaylistBtn').classList.toggle('active', mode === 'playlist');
    document.getElementById('segChaptersBtn').classList.toggle('active', mode === 'chapters');
    document.getElementById('playlistToolbar').style.display = mode === 'playlist' ? 'flex' : 'none';
    renderQueueList();
  }

  function renderQueueList() {
    const pl = cachedDetails.playlist || [];
    const chaps = cachedDetails.chapters || [];
    document.getElementById('plCountLabel').textContent = pl.length;
    document.getElementById('chapCountLabel').textContent = chaps.length;

    const container = document.getElementById('queueListContainer');
    if (queueSubMode === 'playlist') {
      const q = (document.getElementById('queueSearchBox').value || '').trim().toLowerCase();
      const filtered = q ? pl.filter(p => (p.title || '').toLowerCase().includes(q)) : pl;
      if (filtered.length === 0) {
        container.innerHTML = `<div class="empty-state">${pl.length === 0 ? 'Playlist is empty' : 'No matching items'}</div>`;
        return;
      }
      container.innerHTML = filtered.map(item => `
        <div class="list-item ${item.isCurrent ? 'active' : ''}" onclick="triggerCmd('play_index', ${item.index}, 'Loading Item')">
          <div class="list-main">
            <div class="list-title">${escapeHtml(item.title)}</div>
            <div class="list-sub">${item.isCurrent ? 'Now Playing' : 'Item #' + (item.index + 1)}</div>
          </div>
          <span class="list-badge">${item.duration > 0 ? formatTime(item.duration) : ''}</span>
        </div>`).join('');
    } else {
      if (chaps.length === 0) {
        container.innerHTML = '<div class="empty-state">No chapters embedded in this media</div>';
        return;
      }
      const curPos = lastStatus.pos || 0;
      let activeChapIdx = -1;
      for (let i = 0; i < chaps.length; i++) {
        if (curPos >= chaps[i].time) activeChapIdx = i;
      }
      container.innerHTML = chaps.map((ch, idx) => `
        <div class="list-item ${idx === activeChapIdx ? 'active' : ''}" onclick="triggerCmd('seek', ${ch.time}, 'Jumped to Chapter')">
          <div class="list-main">
            <div class="list-title">${escapeHtml(ch.title)}</div>
            <div class="list-sub">Chapter ${ch.index + 1}</div>
          </div>
          <span class="list-badge">${formatTime(ch.time)}</span>
        </div>`).join('');
    }
  }

  // Keyboard support for PIN if opened from desktop browser
  document.addEventListener('keydown', (e) => {
    if (!document.getElementById('pinSheet').classList.contains('open')) return;
    if (/^[0-9]$/.test(e.key)) pinAppend(e.key);
    else if (e.key === 'Backspace') pinBackspace();
    else if (e.key === 'Escape') closeSheet('pinSheet');
  });

  // Initial auth probe
  (async function initAuthProbe() {
    try {
      const q = savedPin ? `?pin=${encodeURIComponent(savedPin)}` : '';
      const res = await fetch('/api/auth' + q);
      if (res.status === 401) {
        setLockState('locked');
      } else {
        const info = await res.json();
        if (info.pinRequired) setLockState('unlocked');
      }
    } catch {}
  })();

  setInterval(pollStatus, 850);
  setInterval(() => { if (activeTab === 'tracks' || activeTab === 'queue') loadDetails(false); }, 3500);
  pollStatus();
</script>
</body>
</html>
""";
}
