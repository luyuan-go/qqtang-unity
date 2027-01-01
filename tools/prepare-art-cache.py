#!/usr/bin/env python3
"""Prepare local Unity StreamingAssets art, motion, UI skin, audio, metadata & map cache (ZERO images committed to Git).

Priority order for every visual asset:
  1. New Daoist-chibi replacement PNG from local companion repo `qqtang-daoist-remake`
     (auto-discovered via $QQTANG_DAOIST_ART_DIR, sibling directories, or GitHub raw URL).
  2. Original QQTang client .img / data/object.pkg fallback decoded locally from $QQTANG_ORIG_CLIENT_DIR
     or ~/Downloads/.../QQTang-Local/runtime/client-patched.
  3. Unity runtime procedural fallback if neither is cached locally.

All outputs go to gitignored directories:
  - client/Assets/StreamingAssets/ArtCache/
  - client/Assets/StreamingAssets/LocalMaps/
  - client/Assets/StreamingAssets/Catalogs/
"""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import io
import json
import os
import re
import shutil
import struct
import sys
import urllib.request
import zlib
from pathlib import Path
from tempfile import NamedTemporaryFile
from typing import Dict, List, Optional, Tuple

try:
    from PIL import Image as PilImage
except Exception:
    PilImage = None

REMAKE_RAW_BASE = (
    "https://raw.githubusercontent.com/"
    "luhailong-java/qqtang-daoist-remake/codex/initial-public"
)


def _discover_default_remake_candidates() -> List[Path]:
    candidates: List[Path] = []
    env_dir = os.environ.get("QQTANG_DAOIST_ART_DIR", "").strip()
    if env_dir:
        candidates.append(Path(env_dir))
    repo_root = Path(__file__).resolve().parents[1]
    candidates.append(repo_root.parent / "qqtang-daoist-remake")
    candidates.append(repo_root / "art")
    for letter in "DEFGC":
        drive_root = Path(f"{letter}:/")
        if drive_root.exists():
            candidates.append(drive_root / "work" / "qqtang-daoist-remake")
    return candidates


def _discover_default_original_client_candidates() -> List[Path]:
    candidates: List[Path] = []
    env_dir = os.environ.get("QQTANG_ORIG_CLIENT_DIR", "").strip()
    if env_dir:
        candidates.append(Path(env_dir))
    home = Path.home()
    candidates.extend([
        home / "Downloads" / "ABDM" / "Compressed" / "QQTang-Local" / "QQTang-Local" / "runtime" / "client-patched",
        home / "Downloads" / "QQTang-Local" / "QQTang-Local" / "runtime" / "client-patched",
        home / "Downloads" / "QQTang-Local" / "runtime" / "client-patched",
    ])
    return candidates


DEFAULT_LOCAL_REMAKE_CANDIDATES = _discover_default_remake_candidates()
DEFAULT_ORIGINAL_CLIENT_CANDIDATES = _discover_default_original_client_candidates()

CORE_DAOIST_ASSETS: Dict[str, str] = {
    # 4 starter roles idle 4-dir
    "characters/role_0_S": "assets/characters/idle/v1/daoist-child-S.png",
    "characters/role_0_N": "assets/characters/idle/v1/daoist-child-N.png",
    "characters/role_0_E": "assets/characters/idle/v1/daoist-child-E.png",
    "characters/role_0_W": "assets/characters/idle/v1/daoist-child-W.png",
    "characters/role_1_S": "assets/characters/idle/v1/moon-shadow-S.png",
    "characters/role_1_N": "assets/characters/idle/v1/moon-shadow-N.png",
    "characters/role_1_E": "assets/characters/idle/v1/moon-shadow-E.png",
    "characters/role_1_W": "assets/characters/idle/v1/moon-shadow-W.png",
    "characters/role_2_S": "assets/characters/idle/v1/mountain-guardian-S.png",
    "characters/role_2_N": "assets/characters/idle/v1/mountain-guardian-N.png",
    "characters/role_2_E": "assets/characters/idle/v1/mountain-guardian-E.png",
    "characters/role_2_W": "assets/characters/idle/v1/mountain-guardian-W.png",
    "characters/role_3_S": "assets/characters/idle/v1/lotus-healer-S.png",
    "characters/role_3_N": "assets/characters/idle/v1/lotus-healer-N.png",
    "characters/role_3_E": "assets/characters/idle/v1/lotus-healer-E.png",
    "characters/role_3_W": "assets/characters/idle/v1/lotus-healer-W.png",
    # Trapped-in-bubble Daoist sprites for core 4 roles
    "characters/trapped_0": "assets/characters/trapped/v2/daoist-child.png",
    "characters/trapped_1": "assets/characters/trapped/v2/moon-shadow.png",
    "characters/trapped_2": "assets/characters/trapped/v2/mountain-guardian.png",
    "characters/trapped_3": "assets/characters/trapped/v2/lotus-healer.png",
    # Dedicated Daoist portraits for all 16 playable roles (all 16 unified to Spring Festival v6 Image 2.6 max)
    "portraits/role_1": "assets/ui/spring-festival-v6/portrait_role_1_spring.png",
    "portraits/role_2": "assets/ui/spring-festival-v6/portrait_role_2_spring.png",
    "portraits/role_3": "assets/ui/spring-festival-v6/portrait_role_3_spring.png",
    "portraits/role_4": "assets/ui/spring-festival-v6/portrait_role_4_spring.png",
    "portraits/role_5": "assets/characters/portraits-spring-v6/role_5.png",
    "portraits/role_6": "assets/characters/portraits-spring-v6/role_6.png",
    "portraits/role_7": "assets/characters/portraits-spring-v6/role_7.png",
    "portraits/role_8": "assets/characters/portraits-spring-v6/role_8.png",
    "portraits/role_9": "assets/characters/portraits-spring-v6/role_9.png",
    "portraits/role_13": "assets/characters/portraits-spring-v6/role_13.png",
    "portraits/role_14": "assets/characters/portraits-spring-v6/role_14.png",
    "portraits/role_18": "assets/characters/portraits-spring-v6/role_18.png",
    "portraits/role_19": "assets/characters/portraits-spring-v6/role_19.png",
    "portraits/role_20": "assets/characters/portraits-spring-v6/role_20.png",
    "portraits/role_21": "assets/characters/portraits-spring-v6/role_21.png",
    "portraits/role_22": "assets/characters/portraits-spring-v6/role_22.png",
    # All 8 native transformation Daoist avatars (downscaled cleanly to 256px when PIL is available)
    "transforms/avatar_41": "assets/characters/motion-generated/transformations/avatar-41-qingyu-cloud-duck/master.png",
    "transforms/avatar_42": "assets/characters/motion-generated/transformations/avatar-42-ink-horn-fox/master.png",
    "transforms/avatar_43": "assets/characters/motion-generated/transformations/avatar-43-ruyi-lingzhi-spirit/master.png",
    "transforms/avatar_44": "assets/characters/motion-generated/transformations/avatar-44-jade-palm-bamboo-bear/master.png",
    "transforms/avatar_45": "assets/characters/motion-generated/transformations/avatar-45-cloud-lantern-spirit/master.png",
    "transforms/avatar_46": "assets/characters/motion-generated/transformations/avatar-46-golden-gourd-sage/master.png",
    "transforms/avatar_54": "assets/characters/motion-generated/transformations/avatar-54-jade-shell-crab/master.png",
    "transforms/avatar_55": "assets/characters/motion-generated/transformations/avatar-55-jade-stone-axe-child/master.png",
    # Multi-frame Daoist bubble animations
    "effects/bubble": "assets/effects/bubbles/bomb-1/00.png",
    "effects/bubble_f0": "assets/effects/bubbles/bomb-1/00.png",
    "effects/bubble_f1": "assets/effects/bubbles/bomb-1/01.png",
    "effects/bubble_f2": "assets/effects/bubbles/bomb-1/03.png",
    "effects/bubble_alt_f0": "assets/effects/bubbles/bomb-4/00.png",
    "effects/bubble_alt_f1": "assets/effects/bubbles/bomb-4/01.png",
    "effects/bubble_alt_f2": "assets/effects/bubbles/bomb-4/02.png",
    "effects/bubble_alt_f3": "assets/effects/bubbles/bomb-4/03.png",
    # Cosmetic bubble skins, keyed by the equipped bubble item ID; Daoist art only, frames sized like bubble_f0..f2
    # (scripts/export-bubble-skins.py in the art repo).
    "skins/bubble_1189_f0": "assets/effects/bubbles/skins/1189/00.png",
    "skins/bubble_1189_f1": "assets/effects/bubbles/skins/1189/01.png",
    "skins/bubble_1189_f2": "assets/effects/bubbles/skins/1189/02.png",
    "skins/bubble_1445_f0": "assets/effects/bubbles/skins/1445/00.png",
    "skins/bubble_1445_f1": "assets/effects/bubbles/skins/1445/01.png",
    "skins/bubble_1445_f2": "assets/effects/bubbles/skins/1445/02.png",
    "skins/bubble_256_f0": "assets/effects/bubbles/skins/256/00.png",
    "skins/bubble_256_f1": "assets/effects/bubbles/skins/256/01.png",
    "skins/bubble_256_f2": "assets/effects/bubbles/skins/256/02.png",
    "skins/bubble_414_f0": "assets/effects/bubbles/skins/414/00.png",
    "skins/bubble_414_f1": "assets/effects/bubbles/skins/414/01.png",
    "skins/bubble_414_f2": "assets/effects/bubbles/skins/414/02.png",
    # Battle cosmetics of the pass rewards, keyed by item ID: one image each, scaled in battle by its longest side
    # (scripts/export-battle-cosmetics.py in the art repo).
    "skins/footprint_400": "assets/effects/cosmetics/footprint/400.png",
    "skins/footprint_401": "assets/effects/cosmetics/footprint/401.png",
    "skins/footprint_1008": "assets/effects/cosmetics/footprint/1008.png",
    "skins/footprint_1042": "assets/effects/cosmetics/footprint/1042.png",
    "skins/phantom_329": "assets/effects/cosmetics/phantom/329.png",
    "skins/phantom_231": "assets/effects/cosmetics/phantom/231.png",
    "skins/phantom_330": "assets/effects/cosmetics/phantom/330.png",
    "skins/phantom_1006": "assets/effects/cosmetics/phantom/1006.png",
    "skins/entrance_12": "assets/effects/cosmetics/entrance/12.png",
    "skins/entrance_13": "assets/effects/cosmetics/entrance/13.png",
    # Waiting-room cosmetics (runtime: ArtAssetResolver.GetCosmeticSprite("background" / "namecard", itemId))
    "skins/background_2435": "assets/ui/room-themes/2435.png",
    "skins/background_4606": "assets/ui/room-themes/4606.png",
    "skins/namecard_12002": "assets/ui/namecards/12002.png",
    "skins/namecard_12003": "assets/ui/namecards/12003.png",
    "skins/namecard_12004": "assets/ui/namecards/12004.png",
    # The matching flames of bubble skins, all 9 frames or none (runtime: ArtAssetResolver.GetAnimatedFlameSprite)
    **{f"skins/flame_{skin}_f{f}": f"assets/effects/flames/skins/{skin}/{f:02d}.png" for skin in (1189, 1445) for f in range(9)},
    # Full 9-frame Daoist cloud flame10 sequence
    "effects/flame": "assets/effects/flames/flame10/00.png",
    "effects/flame_f0": "assets/effects/flames/flame10/00.png",
    "effects/flame_f1": "assets/effects/flames/flame10/01.png",
    "effects/flame_f2": "assets/effects/flames/flame10/02.png",
    "effects/flame_f3": "assets/effects/flames/flame10/03.png",
    "effects/flame_f4": "assets/effects/flames/flame10/04.png",
    "effects/flame_f5": "assets/effects/flames/flame10/05.png",
    "effects/flame_f6": "assets/effects/flames/flame10/06.png",
    "effects/flame_f7": "assets/effects/flames/flame10/07.png",
    "effects/flame_f8": "assets/effects/flames/flame10/08.png",
    # Full 9-frame Daoist jade protection-bubble aura (magic3)
    "effects/shield": "assets/effects/states/protection-bubble/02.png",
    "effects/shield_f0": "assets/effects/states/protection-bubble/00.png",
    "effects/shield_f1": "assets/effects/states/protection-bubble/01.png",
    "effects/shield_f2": "assets/effects/states/protection-bubble/02.png",
    "effects/shield_f3": "assets/effects/states/protection-bubble/03.png",
    "effects/shield_f4": "assets/effects/states/protection-bubble/04.png",
    "effects/shield_f5": "assets/effects/states/protection-bubble/05.png",
    "effects/shield_f6": "assets/effects/states/protection-bubble/06.png",
    "effects/shield_f7": "assets/effects/states/protection-bubble/07.png",
    # Full 8-frame Daoist cloudburst explosion (magic13)
    "effects/burst_f0": "assets/effects/states/cloudburst-explosion/00.png",
    "effects/burst_f1": "assets/effects/states/cloudburst-explosion/01.png",
    "effects/burst_f2": "assets/effects/states/cloudburst-explosion/02.png",
    "effects/burst_f3": "assets/effects/states/cloudburst-explosion/03.png",
    "effects/burst_f4": "assets/effects/states/cloudburst-explosion/04.png",
    "effects/burst_f5": "assets/effects/states/cloudburst-explosion/05.png",
    "effects/burst_f6": "assets/effects/states/cloudburst-explosion/06.png",
    "effects/burst_f7": "assets/effects/states/cloudburst-explosion/07.png",
    # Rescue cloud arcs (magic40/41) & objective bun
    "effects/rescue_lower": "assets/effects/states/rescue-lower-cloud-arc/00.png",
    "effects/rescue_upper": "assets/effects/states/rescue-upper-cloud-arc/00.png",
    "effects/bun": "assets/runtime/battle-props-20261112/bun.png",
    # Air-drop crane, 4-frame wing beat (runtime: ArtAssetResolver.GetAirDropBirdSprite; no bird is drawn without it)
    **{f"effects/airdrop_bird_f{f}": f"assets/effects/airdrop-bird/{f:02d}.png" for f in range(4)},
    # Core needle, HUD action items & temporary props (18 battlefield pickups + v2 HUD & drops)
    "pickups/scene_63": "assets/runtime/battle-props-20261112/needle.png",
    "pickups/scene_41": "assets/items/pickups-v2/scene_41.png",
    "pickups/scene_42": "assets/items/pickups-v2/scene_42.png",
    "pickups/scene_43": "assets/items/pickups-v2/scene_43.png",
    "pickups/scene_44": "assets/items/pickups-v2/scene_44.png",
    "pickups/scene_46": "assets/items/pickups-v2/scene_46.png",
    "pickups/scene_64": "assets/items/pickups-v2/scene_64.png",
    "pickups/shield_prop": "assets/runtime/battle-props-20261112/shield.png",
    "items/item_30098": "assets/items/missing-catalog-v1/item_30098.png",
    "items/item_30099": "assets/items/missing-catalog-v1/item_30099.png",
    "pets/pet_100": "assets/pets/daoist-v1/pet_100.png",
    **{f"chatbg/chat_{i}": f"assets/ui/chatbg-v1/chat_{i}.png" for i in range(10)},
    # Branding & Settlement Crests
    "ui/logo": "assets/ui/spring-festival-v6/logo_spring.png",
    "ui/victory": "assets/ui/results/victory.png",
    "ui/defeat": "assets/ui/results/defeat.png",
    "ui/draw": "assets/ui/results/draw.png",
    # Full Daoist 9-Slice UI Kit (frames, cards, plaques, buttons) + Spring Festival v6 Hero Art
    "ui/window_frame": "assets/ui/window-frame.png",
    "ui/window_frame_spring": "assets/ui/spring-festival-v6/window_frame_spring.png",
    "ui/dialog_frame_spring": "assets/ui/spring-festival-v5/dialog/master-v1.png",
    "ui/login_bg_spring": "assets/ui/spring-festival-v6/login_bg_spring.png",
    "ui/lobby_room_bg_spring": "assets/ui/spring-festival-v6/lobby_room_bg_spring.png",
    "ui/battle_arena_bg_spring": "assets/ui/battle_arena_bg_spring.png",
    "ui/hud_bar_spring": "assets/ui/controls-v2/hud_bar_spring.png",
    "ui/primary_btn_spring": "assets/ui/controls-v2/primary_btn_spring.png",
    "ui/seat_card_spring": "assets/ui/spring-festival-v6/seat_card_spring.png",
    "ui/paper_card": "assets/ui/paper-card.png",
    "ui/title_plaque": "assets/ui/title-plaque.png",
    "ui/primary_normal": "assets/ui/controls-v2/primary_normal.png",
    "ui/primary_hover": "assets/ui/controls-v2/primary_hover.png",
    "ui/primary_pressed": "assets/ui/controls-v2/primary_pressed.png",
    # Daoist UI Controls v2 (sleek 9-slice tabs, pill buttons, inputs, checkboxes, sliders, scrollbars)
    "ui/controls/tab_normal": "assets/ui/controls-v2/tab_normal.png",
    "ui/controls/tab_active": "assets/ui/controls-v2/tab_active.png",
    "ui/controls/secondary_normal": "assets/ui/controls-v2/secondary_normal.png",
    "ui/controls/secondary_hover": "assets/ui/controls-v2/secondary_hover.png",
    "ui/controls/input_normal": "assets/ui/controls-v2/input_normal.png",
    "ui/controls/input_focus": "assets/ui/controls-v2/input_focus.png",
    "ui/controls/input_disabled": "assets/ui/controls-v2/input_disabled.png",
    "ui/icons/spirit_stone": "assets/ui/controls-v2/spirit_stone.png",
    "ui/icons/sugar_coin": "assets/ui/controls-v2/sugar_coin.png",
    "ui/icons/pass_lock": "assets/ui/controls-v2/pass_lock.png",
    "ui/icons/gift": "assets/ui/controls-v2/gift.png",
    "ui/arena_corner": "assets/ui/controls-v2/arena_corner.png",
    "ui/controls/checkbox_off": "assets/ui/controls/checkbox-off.png",
    "ui/controls/checkbox_on": "assets/ui/controls/checkbox-on.png",
    "ui/controls/slider_track": "assets/ui/controls/slider-track.png",
    "ui/controls/slider_knob": "assets/ui/controls/slider-knob.png",
    "ui/controls/scroll_track": "assets/ui/controls/scroll-track.png",
    "ui/controls/scroll_thumb": "assets/ui/controls/scroll-thumb.png",
    # Daoist Painted UI Icons & Semantic Icons
    "ui/icons/chat": "assets/ui/icons/chat.png",
    "ui/icons/exit": "assets/ui/icons/exit.png",
    "ui/icons/help": "assets/ui/icons/help.png",
    "ui/icons/home": "assets/ui/icons/home.png",
    "ui/icons/lock": "assets/ui/icons/lock.png",
    "ui/icons/person": "assets/ui/icons/person.png",
    "ui/icons/plus": "assets/ui/icons/plus.png",
    "ui/icons/ready": "assets/ui/icons/ready.png",
    "ui/icons/records": "assets/ui/icons/records.png",
    "ui/icons/refresh": "assets/ui/icons/refresh.png",
    "ui/icons/rooms": "assets/ui/icons/rooms.png",
    "ui/icons/search": "assets/ui/icons/search.png",
    "ui/icons/settings": "assets/ui/icons/settings.png",
    "ui/icons/shop": "assets/ui/icons/shop.png",
    "ui/icons/sound": "assets/ui/icons/sound.png",
    "ui/icons/team": "assets/ui/icons/team.png",
    "ui/semantic/backpack": "assets/ui/semantic-extra/backpack.png",
    "ui/semantic/forge": "assets/ui/semantic-extra/forge.png",
    "ui/semantic/friends": "assets/ui/semantic-extra/friends.png",
    "ui/semantic/guild": "assets/ui/semantic-extra/guild.png",
    "ui/semantic/pet_card": "assets/ui/semantic-extra/pet-card.png",
    "ui/semantic/private_chat": "assets/ui/semantic-extra/private-chat.png",
    "ui/semantic/add_friend": "assets/ui/semantic-extra/add-friend.png",
    "ui/semantic/mute": "assets/ui/semantic-extra/mute.png",
    # Mobile Touch D-Pad & Action Icons
    "ui/touch/up": "assets/ui/touch-icons-20261113/up.png",
    "ui/touch/down": "assets/ui/touch-icons-20261113/down.png",
    "ui/touch/left": "assets/ui/touch-icons-20261113/left.png",
    "ui/touch/right": "assets/ui/touch-icons-20261113/right.png",
    "ui/actions/play": "assets/ui/action-icons-20261112/play.png",
    "ui/actions/pause": "assets/ui/action-icons-20261112/pause.png",
    "ui/actions/close": "assets/ui/controls-v2/close.png",
    "ui/actions/next": "assets/ui/action-icons-20261112/next.png",
}

DAOIST_AUDIO_CLIPS: List[str] = [
    "bubble-burst",
    "bubble-kick",
    "bubble-place",
    "bun-delivery",
    "damage",
    "defeat",
    "draw",
    "eliminated",
    "music-battle",
    "music-lobby",
    "needle",
    "pickup",
    "rescued",
    "respawn",
    "shield",
    "trapped",
    "ui-click",
    "victory",
    "wave",
    "wood-break",
    "wood-push",
]

# Downscale oversized masters to mobile/WebGL-friendly RGBA PNGs in cache
DOWNSCALE_PREFIXES: Dict[str, int] = {
    "transforms/": 256,
    "creatures/": 256,
    "portraits/": 512,
}

# Exact per-key downscale limits for Spring Festival v6 UI sprites
DOWNSCALE_EXACT_KEYS: Dict[str, int] = {
    "ui/logo": 1024,
    "ui/hud_bar_spring": 1024,
    "ui/primary_btn_spring": 768,
    "ui/seat_card_spring": 512,
}

# Tight-crop transparent margins (with 2px pad) so 9-slice borders align to exact painted chrome edges
TRIM_ALPHA_KEYS = {
    "ui/logo",
    "ui/hud_bar_spring",
    "ui/primary_btn_spring",
    "ui/seat_card_spring",
    "portraits/role_1",
    "portraits/role_2",
    "portraits/role_3",
    "portraits/role_4",
}


def encode_rgba_png(width: int, height: int, rgba: bytes) -> bytes:
    """Minimal stdlib PNG encoder (RGBA8) so no Pillow dependency is required."""
    raw = bytearray()
    stride = width * 4
    for y in range(height):
        raw.append(0)
        start = y * stride
        raw.extend(rgba[start : start + stride])

    def chunk(tag: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    idat = zlib.compress(bytes(raw), level=6)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b"")


def decode_dimg_first_frame_with_dims(data: bytes) -> Optional[Tuple[bytes, int, int]]:
    """Decode the first visible frame of a QQF\\x1ADIMG container to (RGBA PNG, logicalWidth, logicalHeight)."""
    if len(data) < 40 or data[:8] != b"QQF\x1aDIMG":
        return None
    version, frame_info_size, frame_count, _directions = struct.unpack_from("<4I", data, 8)
    if version not in (65536, 65537) or frame_info_size != 24 or frame_count < 1:
        return None

    cursor = 40
    for _ in range(frame_count):
        if cursor + 16 > len(data):
            return None
        marker, _x, _y, mode = struct.unpack_from("<IiiI", data, cursor)
        cursor += 16
        if marker != 0:
            return None
        if mode == 0:
            continue
        if cursor + 12 > len(data):
            return None
        width, height, _unk = struct.unpack_from("<3I", data, cursor)
        cursor += 12
        if width == 0 or height == 0 or width > 4096 or height > 4096:
            continue
        count = width * height
        if mode in (3, 0x11000000):
            payload_len = count * 3
            if cursor + payload_len > len(data):
                return None
            payload = data[cursor : cursor + payload_len]
            rgba = bytearray(count * 4)
            for i in range(count):
                val = payload[2 * i] | (payload[2 * i + 1] << 8)
                alpha = min(32, payload[count * 2 + i])
                rgba[4 * i] = ((val >> 11) & 31) * 255 // 31
                rgba[4 * i + 1] = ((val >> 5) & 63) * 255 // 63
                rgba[4 * i + 2] = (val & 31) * 255 // 31
                rgba[4 * i + 3] = (alpha * 255 + 16) // 32
            return encode_rgba_png(width, height, bytes(rgba)), width, height
        if mode == 8:
            payload_len = count * 4
            if cursor + payload_len > len(data):
                return None
            payload = data[cursor : cursor + payload_len]
            rgba = bytearray(count * 4)
            for i in range(count):
                b, g, r, a = payload[4 * i : 4 * i + 4]
                rgba[4 * i : 4 * i + 4] = bytes((r, g, b, a))
            return encode_rgba_png(width, height, bytes(rgba)), width, height
        if mode == 16:
            payload_len = count * 3
            if cursor + payload_len > len(data):
                return None
            payload = data[cursor : cursor + payload_len]
            rgba = bytearray(count * 4)
            for i in range(count):
                b, g, r = payload[3 * i : 3 * i + 3]
                rgba[4 * i : 4 * i + 4] = bytes((r, g, b, 255))
            return encode_rgba_png(width, height, bytes(rgba)), width, height
        return None
    return None


def read_png_dims(png_path: Path) -> Optional[Tuple[int, int]]:
    try:
        hdr = png_path.read_bytes()[:24]
        if len(hdr) >= 24 and hdr[:8] == b"\x89PNG\r\n\x1a\n":
            return struct.unpack(">II", hdr[16:24])
    except Exception:
        pass
    return None


def parse_map_elem_py(path: Path) -> Dict[int, Dict[str, int]]:
    """Extract offset=(ox,oy) and size=(fw,fh) from QQTang mapElem.py."""
    result: Dict[int, Dict[str, int]] = {}
    if not path.is_file():
        return result
    txt = path.read_bytes().decode("gb18030", errors="ignore")
    class_re = re.compile(r"^class\s+QQTMapElem([0-9]+)\(QQTMapElem\):")
    img_re = re.compile(r"^imageID\s*=\s*(-?[0-9]+)\s*$")
    size_re = re.compile(r"^size\s*=\s*\(\s*([0-9]+)\s*,\s*([0-9]+)\s*\)\s*$")
    off_re = re.compile(r"^offset\s*=\s*\(\s*(-?[0-9]+)\s*,\s*(-?[0-9]+)\s*\)\s*$")
    cur_id: Optional[int] = None
    cur: Optional[Dict[str, int]] = None

    def commit() -> None:
        if cur_id is not None and cur is not None:
            result[cur_id] = cur

    for raw in txt.splitlines():
        line = raw.strip()
        m = class_re.match(line)
        if m:
            commit()
            cur_id = int(m.group(1))
            cur = {"ox": 0, "oy": 0, "fw": 1, "fh": 1}
            continue
        if cur is None:
            continue
        m = img_re.match(line)
        if m:
            cur_id = int(m.group(1))
            continue
        m = size_re.match(line)
        if m:
            cur["fw"] = int(m.group(1))
            cur["fh"] = int(m.group(2))
            continue
        m = off_re.match(line)
        if m:
            cur["ox"] = int(m.group(1))
            cur["oy"] = int(m.group(2))
            continue
    commit()
    return result


def parse_object_idx(idx_bytes: bytes, pkg_len: int) -> List[Tuple[str, int, int, int]]:
    if len(idx_bytes) < 16:
        return []
    _ver, count, header_size, _total = struct.unpack_from("<4I", idx_bytes, 0)
    cursor = header_size
    entries: List[Tuple[str, int, int, int]] = []
    for _ in range(count):
        if cursor + 2 > len(idx_bytes):
            break
        (name_len,) = struct.unpack_from("<H", idx_bytes, cursor)
        cursor += 2
        if cursor + name_len + 16 > len(idx_bytes):
            break
        name = idx_bytes[cursor : cursor + name_len].decode("ascii", errors="ignore")
        cursor += name_len
        _reserved, offset, raw_size, comp_size = struct.unpack_from("<4I", idx_bytes, cursor)
        cursor += 16
        if comp_size > 0 and offset + comp_size <= pkg_len:
            entries.append((name, offset, raw_size, comp_size))
    return entries


def fetch_remake_bytes(rel_path: str, remake_dir: Optional[Path], staging_dir: Optional[Path] = None) -> Optional[bytes]:
    if staging_dir is not None:
        sp = staging_dir / rel_path
        if sp.is_file():
            return sp.read_bytes()
    if remake_dir is not None:
        p = remake_dir / rel_path
        return p.read_bytes() if p.is_file() else None
    url = f"{REMAKE_RAW_BASE}/{rel_path.lstrip('./')}"
    req = urllib.request.Request(url, headers={"User-Agent": "qqtang-unity-cache"})
    try:
        with urllib.request.urlopen(req, timeout=20) as resp:
            return resp.read()
    except Exception:
        return None


def maybe_process_png(data: bytes, max_dim: Optional[int], trim_alpha: bool = False) -> bytes:
    if (not max_dim and not trim_alpha) or PilImage is None:
        return data
    try:
        with PilImage.open(io.BytesIO(data)) as img:
            img = img.convert("RGBA")
            changed = False
            if trim_alpha:
                alpha = img.getchannel("A")
                bbox = alpha.point(lambda p: 255 if p > 8 else 0).getbbox()
                if bbox:
                    pad = 2
                    x0 = max(0, bbox[0] - pad)
                    y0 = max(0, bbox[1] - pad)
                    x1 = min(img.width, bbox[2] + pad)
                    y1 = min(img.height, bbox[3] + pad)
                    if (x0, y0, x1, y1) != (0, 0, img.width, img.height):
                        img = img.crop((x0, y0, x1, y1))
                        changed = True
            if max_dim and max(img.size) > max_dim:
                img.thumbnail((max_dim, max_dim), PilImage.Resampling.LANCZOS)
                changed = True
            if not changed:
                return data
            out = io.BytesIO()
            img.save(out, format="PNG", optimize=True)
            return out.getvalue()
    except Exception:
        return data


def sync_remake_file(
    dst: Path,
    rel_path: str,
    remake_dir: Optional[Path],
    max_dim: Optional[int] = None,
    trim_alpha: bool = False,
    staging_dir: Optional[Path] = None,
) -> Tuple[bool, bool]:
    cached = dst.is_file()
    if cached and remake_dir is None and staging_dir is None:
        return True, False
    src_local = None
    if staging_dir is not None and (staging_dir / rel_path).is_file():
        src_local = staging_dir / rel_path
    elif remake_dir is not None and (remake_dir / rel_path).is_file():
        src_local = remake_dir / rel_path
    src_newer = (
        src_local is not None
        and src_local.is_file()
        and (not cached or src_local.stat().st_mtime > dst.stat().st_mtime)
    )
    if cached and max_dim is not None and not trim_alpha and not src_newer:
        dims = read_png_dims(dst)
        if dims and max(dims) <= max_dim:
            return True, False

    data = fetch_remake_bytes(rel_path, remake_dir, staging_dir=staging_dir)
    if not data:
        return cached, False
    if max_dim is not None or trim_alpha:
        data = maybe_process_png(data, max_dim, trim_alpha=trim_alpha)
    if cached and dst.read_bytes() == data:
        return True, False

    dst.parent.mkdir(parents=True, exist_ok=True)
    temp_path = None
    try:
        with NamedTemporaryFile(dir=dst.parent, delete=False) as output:
            temp_path = Path(output.name)
            output.write(data)
        temp_path.replace(dst)
    finally:
        if temp_path is not None:
            temp_path.unlink(missing_ok=True)
    return True, True


def first_visible_frame(item: dict) -> Optional[dict]:
    return next(
        (frame for frame in item["frames"] if not frame.get("empty") and frame.get("file")),
        None,
    )


def local_inventory_icons(remake_dir: Path, repo_root: Path) -> Dict[str, str]:
    bundle = remake_dir / "assets/native-client-bundle/review-v1/manifest.json"
    catalog = repo_root / "server/data/qqt_item_resources.json"
    if not bundle.is_file() or not catalog.is_file():
        return {}

    items = json.loads(catalog.read_text(encoding="utf-8-sig"))["items"]
    icons_by_path = {
        row["nativePath"].lower(): frame["file"]
        for row in json.loads(bundle.read_text(encoding="utf-8"))["items"]
        if row["nativePath"].lower().startswith("res/uires/icon/")
        if (frame := first_visible_frame(row))
    }
    icons: Dict[str, str] = {}
    for item in items:
        for path in item.get("installed_files", []):
            png = icons_by_path.get(path.lower())
            if png:
                icons[f"items/item_{item['item_id']}"] = png
                break
    return icons


def local_map_replacements(remake_dir: Path, families: set[str]) -> Dict[str, str]:
    selected = remake_dir / "assets/native-client-maps/selected-v1/manifest.json"
    if not selected.is_file():
        return {}

    manifest = json.loads(selected.read_text(encoding="utf-8"))
    replaced = {row["nativePath"] for row in manifest.get("replacedCandidateResources", [])}
    maps: Dict[str, str] = {}
    for row in manifest["items"]:
        if row["nativePath"] not in replaced or not row["defaultInstallEligible"]:
            continue
        if "all" not in families and row["family"].lower() not in families:
            continue
        frame = first_visible_frame(row)
        if frame:
            high_res = frame.get("derivedFrom", {}).get("fullRegisteredOwnFrame", {}).get("file")
            maps[f"maps/elem_{row['elementId']}"] = high_res or frame["file"]
    return maps


def collect_character_motion_jobs(remake_dir: Optional[Path]) -> Tuple[Dict[str, str], Dict[str, int]]:
    """Collect 4-direction run animations for the 4 starter Daoist roles."""
    jobs: Dict[str, str] = {}
    counts: Dict[str, int] = {}
    if remake_dir is None or not remake_dir.is_dir():
        return jobs, counts

    classic_hd_dir = remake_dir / "assets/characters/classic-qqtang-hd/exported"
    steam_hd_dir = remake_dir / "assets/characters/steam-hd-v5/exported"
    unified_dir = remake_dir / "assets/characters/unified-v3/exported"
    if classic_hd_dir.is_dir():
        for rid in (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 14, 15, 16, 18, 19, 20, 21, 22):
            for d in ("N", "E", "S", "W"):
                pngs = sorted(classic_hd_dir.glob(f"run_id_{rid}_{d}_*.png"))
                if not pngs:
                    continue
                counts[f"roleid_{rid}_{d}"] = len(pngs)
                for idx, png in enumerate(pngs):
                    jobs[f"characters/run_id_{rid}_{d}_{idx}"] = png.relative_to(remake_dir).as_posix()
                if 1 <= rid <= 4:
                    slot = rid - 1
                    counts[f"role_{slot}_{d}"] = len(pngs)
                    for idx, png in enumerate(pngs):
                        jobs[f"characters/run_{slot}_{d}_{idx}"] = png.relative_to(remake_dir).as_posix()
        if jobs:
            myth_hd_dir = remake_dir / "assets/characters/mythology-hd/exported"
            if myth_hd_dir.is_dir():
                for png in sorted(myth_hd_dir.glob("myth_run_*.png")):
                    # myth_run_{slug}_{D}_{idx}
                    parts = png.stem.rsplit("_", 2)
                    if len(parts) == 3 and parts[1] in ("N", "E", "S", "W") and parts[2].isdigit():
                        slug = parts[0][len("myth_run_"):]
                        d, idx = parts[1], int(parts[2])
                        ck = f"myth_{slug}_{d}"
                        counts[ck] = max(counts.get(ck, 0), idx + 1)
                        jobs[f"characters/{png.stem}"] = png.relative_to(remake_dir).as_posix()
            return jobs, counts
    if steam_hd_dir.is_dir() or unified_dir.is_dir():
        for slot in range(4):
            for d in ("N", "E", "S", "W"):
                pngs = sorted(steam_hd_dir.glob(f"run_{slot}_{d}_*.png")) if steam_hd_dir.is_dir() else []
                if not pngs and unified_dir.is_dir():
                    pngs = sorted(unified_dir.glob(f"run_{slot}_{d}_*.png"))
                if not pngs:
                    continue
                counts[f"role_{slot}_{d}"] = len(pngs)
                for idx, png in enumerate(pngs):
                    jobs[f"characters/run_{slot}_{d}_{idx}"] = png.relative_to(remake_dir).as_posix()
        if jobs:
            myth_hd_dir = remake_dir / "assets/characters/mythology-hd/exported"
            if myth_hd_dir.is_dir():
                for png in sorted(myth_hd_dir.glob("myth_run_*.png")):
                    # myth_run_{slug}_{D}_{idx}
                    parts = png.stem.rsplit("_", 2)
                    if len(parts) == 3 and parts[1] in ("N", "E", "S", "W") and parts[2].isdigit():
                        slug = parts[0][len("myth_run_"):]
                        d, idx = parts[1], int(parts[2])
                        ck = f"myth_{slug}_{d}"
                        counts[ck] = max(counts.get(ck, 0), idx + 1)
                        jobs[f"characters/{png.stem}"] = png.relative_to(remake_dir).as_posix()
            return jobs, counts

    dir_sources: Dict[Tuple[int, str], Path] = {
        (0, "N"): remake_dir / "assets/characters/motion-continuation-20261112/daoist-child-north/frames",
        (0, "E"): remake_dir / "assets/characters/motion-continuation-20261112/daoist-child-east/frames",
        (0, "S"): remake_dir / "assets/characters/motion-continuation-20261113/daoist-child-south/frames",
        (0, "W"): remake_dir / "assets/characters/motion-continuation-20261113/daoist-child-west/frames",
        (1, "N"): remake_dir / "assets/characters/motion-continuation-20261113/moon-shadow-north/frames",
        (1, "E"): remake_dir / "assets/characters/motion-continuation-20261112/moon-shadow-east/frames",
        (1, "S"): remake_dir / "assets/characters/motion-continuation-20261113/moon-shadow-south/frames",
        (1, "W"): remake_dir / "assets/characters/motion-continuation-20261113/moon-shadow-west/frames",
        (2, "N"): remake_dir / "assets/characters/motion/mountain-guardian/run/N",
        (2, "E"): remake_dir / "assets/characters/motion/mountain-guardian/run/E",
        (2, "S"): remake_dir / "assets/characters/motion/mountain-guardian/run/S",
        (2, "W"): remake_dir / "assets/characters/motion/mountain-guardian/run/W",
        (3, "N"): remake_dir / "assets/characters/motion/lotus-healer/run/N",
        (3, "E"): remake_dir / "assets/characters/motion/lotus-healer/run/E",
        (3, "S"): remake_dir / "assets/characters/motion/lotus-healer/run/S",
        (3, "W"): remake_dir / "assets/characters/motion/lotus-healer/run/W",
    }

    for (slot, d), folder in dir_sources.items():
        if not folder.is_dir():
            continue
        pngs = sorted(folder.glob("*.png"))
        if not pngs:
            continue
        counts[f"role_{slot}_{d}"] = len(pngs)
        for idx, png in enumerate(pngs):
            rel = png.relative_to(remake_dir).as_posix()
            jobs[f"characters/run_{slot}_{d}_{idx}"] = rel

    return jobs, counts


def sync_local_maps(original_client: Path, maps_out: Path) -> int:
    maps_out.mkdir(parents=True, exist_ok=True)
    copied = 0
    map_src = original_client / "map"
    if map_src.is_dir():
        for f in map_src.iterdir():
            if f.suffix.lower() in (".map", ".py"):
                shutil.copy2(f, maps_out / f.name)
                copied += 1
    elem_py = original_client / "object" / "mapElem" / "mapElem.py"
    if elem_py.is_file():
        shutil.copy2(elem_py, maps_out / "mapElem.py")
        copied += 1
    return copied


def sync_catalogs(repo_root: Path, original_client: Path, catalogs_out: Path) -> int:
    """Copy server JSON catalogs and optional Commodity.ini into gitignored StreamingAssets/Catalogs for standalone builds."""
    catalogs_out.mkdir(parents=True, exist_ok=True)
    server_dir = repo_root / "server"
    candidates = [
        server_dir / "data" / "qqt_competitive_map_rules.json",
        server_dir / "data" / "qqt_combine_recipes.json",
        server_dir / "data" / "qqt_pet_catalog.json",
        server_dir / "docs" / "item-id-catalog.json",
        original_client / "Commodity.ini",
        original_client / "config" / "Commodity.ini",
        server_dir / "data" / "Commodity.ini",
    ]
    copied = 0
    seen = set()
    for src in candidates:
        if src.is_file() and src.name not in seen:
            shutil.copy2(src, catalogs_out / src.name)
            seen.add(src.name)
            copied += 1
    return copied


def resolve_default_path(candidates: List[Path], fallback: Optional[Path]) -> Optional[Path]:
    for c in candidates:
        if c.is_dir():
            return c
    return fallback


def main() -> int:
    repo_root = Path(__file__).resolve().parent.parent
    default_remake = resolve_default_path(DEFAULT_LOCAL_REMAKE_CANDIDATES, None)
    default_orig = resolve_default_path(DEFAULT_ORIGINAL_CLIENT_CANDIDATES, DEFAULT_ORIGINAL_CLIENT_CANDIDATES[0])

    parser = argparse.ArgumentParser(description="Prepare local StreamingAssets ArtCache, Audio, Metadata, Catalogs & LocalMaps")
    parser.add_argument("--remake-dir", type=Path, default=default_remake, help="Local clone of qqtang-daoist-remake")
    parser.add_argument(
        "--original-client",
        type=Path,
        default=default_orig,
        help="Local QQTang-Local/runtime/client-patched directory",
    )
    parser.add_argument("--families", type=str, default="all", help="Map families or 'all'")
    parser.add_argument("--max-fallback", type=int, default=0, help="Max original .img fallbacks to decode per run (0=all)")
    parser.add_argument("--max-icons", type=int, default=0, help="Max Daoist item icons to download from assets/items/art.json (0=all)")
    parser.add_argument("--max-creatures", type=int, default=32, help="Max Daoist exploration creature/boss masters to cache (0=all)")
    parser.add_argument("--no-audio", action="store_true", help="Skip downloading Daoist WAV audio clips")
    parser.add_argument("--no-icons", action="store_true", help="Skip downloading Daoist item icons")
    parser.add_argument("--skip-remote", action="store_true", help="Skip fetching remote daoist-remake assets")
    parser.add_argument("--profile", choices=("steam", "webgl"), default="steam", help="Asset resolution tier: 'steam' (full HD) or 'webgl' (compact WeChat/Douyin/WebGL memory budget)")
    args = parser.parse_args()

    art_out = repo_root / "client" / "Assets" / "StreamingAssets" / "ArtCache"
    maps_out = repo_root / "client" / "Assets" / "StreamingAssets" / "LocalMaps"
    catalogs_out = repo_root / "client" / "Assets" / "StreamingAssets" / "Catalogs"
    daoist_dir = art_out / "daoist"
    orig_dir = art_out / "original"
    audio_dir = art_out / "audio"
    daoist_dir.mkdir(parents=True, exist_ok=True)
    orig_dir.mkdir(parents=True, exist_ok=True)
    audio_dir.mkdir(parents=True, exist_ok=True)

    manifest: Dict[str, object] = {"entries": {}}
    entries_dict: Dict[str, Dict[str, str]] = manifest["entries"]  # type: ignore[assignment]
    map_elem_meta: Dict[str, Dict[str, int]] = {}
    motion_counts: Dict[str, int] = {}
    creature_ids: List[int] = []

    def record(key: str, source: str, rel_out: str) -> None:
        entries_dict[key] = {"source": source, "path": rel_out}

    # 1. Sync local maps & standalone catalogs
    if args.original_client and args.original_client.is_dir():
        map_count = sync_local_maps(args.original_client, maps_out)
        print(f"[maps] synced {map_count} local map/catalog files from {args.original_client}", flush=True)
    if args.original_client:
        cat_count = sync_catalogs(repo_root, args.original_client, catalogs_out)
        print(f"[catalogs] synced {cat_count} catalog files -> {catalogs_out}", flush=True)

    map_elem_py_defs = parse_map_elem_py(maps_out / "mapElem.py")
    print(f"[mapElem.py] parsed {len(map_elem_py_defs)} element geometry defs", flush=True)

    staging_dir = repo_root / "local-runtime" / "art-staging" / "qqtang-daoist-remake"
    if not staging_dir.is_dir():
        staging_dir = None

    # 2. Collect desired Daoist PNGs (core + UI + motions + pickups + creatures + maps + item icons)
    if args.remake_dir is not None or staging_dir is not None or not args.skip_remote:
        print(f"[remake] source = {args.remake_dir if args.remake_dir else REMAKE_RAW_BASE} (staging={staging_dir})", flush=True)
        jobs = dict(CORE_DAOIST_ASSETS)
        wanted = {f.strip().lower() for f in args.families.split(",") if f.strip()}

        # 2a. All 18 Daoist battlefield pickups
        bf_bytes = fetch_remake_bytes("assets/items/battlefield/art.json", args.remake_dir, staging_dir)
        if bf_bytes:
            try:
                bf_doc = json.loads(bf_bytes.decode("utf-8"))
                for piece in bf_doc.get("pieces", []):
                    sid = piece.get("sceneId")
                    pfile = piece.get("file")
                    if sid is not None and pfile:
                        jobs[f"pickups/scene_{sid}"] = pfile
            except Exception:
                pass

        # 2b. Starter 4 roles full 4-direction run animations
        motion_jobs, motion_counts = collect_character_motion_jobs(staging_dir or args.remake_dir)
        if not motion_jobs and staging_dir is not None and args.remake_dir is not None:
            motion_jobs, motion_counts = collect_character_motion_jobs(args.remake_dir)
        jobs.update(motion_jobs)
        if motion_jobs:
            print(f"[motion] queued {len(motion_jobs)} run frames across {len(motion_counts)} clips", flush=True)

        # 2c. Exploration creatures / Bosses (downscaled to 256px for low VRAM)
        cr_bytes = fetch_remake_bytes("assets/maps/exploration/creatures/art.json", args.remake_dir)
        if cr_bytes:
            try:
                cr_doc = json.loads(cr_bytes.decode("utf-8"))
                masters = cr_doc.get("masters", [])
                if args.max_creatures > 0:
                    masters = masters[: args.max_creatures]
                for m in masters:
                    eid = m.get("entityId")
                    mfile = m.get("file")
                    if eid is not None and mfile:
                        jobs[f"creatures/boss_{eid}"] = mfile
                        creature_ids.append(int(eid))
            except Exception:
                pass

        # 2d. Map elements & exact 40px-logical-pixel metadata (worldFrameWidth/Height, offset, footprint)
        rm_bytes = fetch_remake_bytes("assets/maps/runtime-manifests.json", args.remake_dir)
        if rm_bytes:
            rm = json.loads(rm_bytes.decode("utf-8"))
            all_fams = "all" in wanted
            selected_manifests = [
                m_path
                for m_path in rm.get("manifests", [])
                if all_fams or ((m_path.split("/")[2].lower() if len(m_path.split("/")) >= 3 else "") in wanted)
            ]
            with ThreadPoolExecutor(max_workers=10) as mpool:
                for fam_bytes in mpool.map(lambda p: fetch_remake_bytes(p, args.remake_dir), selected_manifests):
                    if not fam_bytes:
                        continue
                    fam_json = json.loads(fam_bytes.decode("utf-8"))
                    for piece in fam_json.get("pieces", []):
                        eid = piece.get("elementId")
                        pfile = piece.get("file")
                        if eid is not None and pfile:
                            eid_int = int(eid)
                            jobs[f"maps/elem_{eid_int}"] = pfile
                            py_def = map_elem_py_defs.get(eid_int, {})
                            off = piece.get("sourceMapElemOffset")
                            fp = piece.get("sourceFootprintCells")
                            ox = int(off[0]) if isinstance(off, list) and len(off) == 2 else py_def.get("ox", 0)
                            oy = int(off[1]) if isinstance(off, list) and len(off) == 2 else py_def.get("oy", 0)
                            fw = int(fp[0]) if isinstance(fp, list) and len(fp) == 2 else py_def.get("fw", 1)
                            fh = int(fp[1]) if isinstance(fp, list) and len(fp) == 2 else py_def.get("fh", 1)
                            wfw = int(piece.get("worldFrameWidth") or (fw * 40))
                            wfh = int(piece.get("worldFrameHeight") or (fh * 40))
                            map_elem_meta[str(eid_int)] = {
                                "w": wfw,
                                "h": wfh,
                                "ox": ox,
                                "oy": oy,
                                "fw": fw,
                                "fh": fh,
                            }

        for scan_root in [r for r in (args.remake_dir, staging_dir) if r is not None]:
            for v_export in ("assets/ui-v3/exported", "assets/ui-v6/exported", "assets/vfx-v6/exported", "assets/ui-v7/exported"):
                exp_dir = scan_root / v_export
                if not exp_dir.is_dir():
                    continue
                for src_file in sorted(exp_dir.rglob("*")):
                    if not src_file.is_file():
                        continue
                    rel_sub = src_file.relative_to(exp_dir).as_posix()
                    if src_file.suffix.lower() == ".png":
                        jobs[rel_sub[:-4]] = f"{v_export}/{rel_sub}"
                    elif src_file.name in ("slices.txt", "layout_v6.json"):
                        dst_txt = daoist_dir / rel_sub
                        dst_txt.parent.mkdir(parents=True, exist_ok=True)
                        dst_txt.write_bytes(src_file.read_bytes())

            # Interface fonts: Unity has to import these, so they go to Resources (ignored by Git) and not to ArtCache.
            for font in sorted((scan_root / "assets/ui-v7/fonts").glob("*.*")):
                dst_font = repo_root / "client/Assets/Resources/Fonts" / font.name
                if not dst_font.is_file() or dst_font.read_bytes() != font.read_bytes():
                    dst_font.parent.mkdir(parents=True, exist_ok=True)
                    dst_font.write_bytes(font.read_bytes())

            jobs.update(local_map_replacements(scan_root, wanted))
            for folder, prefix in (
                ("assets/characters/unified-v3/exported", "characters"),
                ("assets/characters/steam-hd-v5/exported", "characters"),
                ("assets/characters/classic-qqtang-hd/exported", "characters"),
                ("assets/characters/classic-qqtang-hd/portraits", "portraits"),
                ("assets/characters/mythology-hd/exported", "characters"),
                ("assets/characters/mythology-hd/portraits", "portraits"),
                ("assets/maps/redesign-v2/exported", "maps"),
                ("assets/maps/redesign-v2/legacy-mirror", "maps"),
                ("assets/maps/unified-v3/exported", "maps"),
                ("assets/maps/steam-hd-v5/exported", "maps"),
                ("assets/maps/thumbs", "maps"),
                ("assets/items/pickups-v2", "pickups"),
                ("assets/items/missing-catalog-v1", "items"),
                ("assets/pets/daoist-v1", "pets"),
            ):
                pdir = scan_root / folder
                if pdir.is_dir():
                    for png in pdir.glob("*.png"):
                        if png.stem.startswith(("role_", "roleid_", "trapped_", "avatar_", "figure_", "myth_", "elem_", "ground_slab_", "thumb_", "scene_", "item_", "pet_")):
                            jobs[f"{prefix}/{png.stem}"] = f"{folder}/{png.name}"

        if not args.no_icons:
            icons: Dict[str, str] = {}
            art_json_bytes = fetch_remake_bytes("assets/items/art.json", args.remake_dir)
            if art_json_bytes:
                try:
                    art_doc = json.loads(art_json_bytes.decode("utf-8"))
                    for it in art_doc.get("items", []):
                        iid = it.get("itemId")
                        ifile = it.get("file")
                        if iid is None or not ifile:
                            continue
                        icons[f"items/item_{iid}"] = ifile
                except Exception:
                    pass

            if args.remake_dir is not None:
                for key, rel_path in local_inventory_icons(args.remake_dir, repo_root).items():
                    icons.setdefault(key, rel_path)
            icon_jobs = [(key, path) for key, path in icons.items() if not jobs.get(key, "").startswith("assets/ui-v7/")]  # newer pictures
            if args.max_icons > 0:
                icon_jobs = icon_jobs[: args.max_icons]
            jobs.update(icon_jobs)

        def target_max_dim(key: str) -> Optional[int]:
            if args.profile == "webgl":
                if key.startswith("characters/"):
                    return 256
                if key.startswith("maps/ground_slab_"):
                    return 512
                if key.startswith("maps/elem_"):
                    return 256
                if key.startswith("ui/"):
                    return 1024
            if key in DOWNSCALE_EXACT_KEYS:
                return DOWNSCALE_EXACT_KEYS[key]
            for prefix, lim in DOWNSCALE_PREFIXES.items():
                if key.startswith(prefix):
                    return lim
            return None

        def fetch_one(item: Tuple[str, str]) -> Tuple[str, bool, bool]:
            key, rel_src = item
            ok, updated = sync_remake_file(
                daoist_dir / f"{key}.png",
                rel_src,
                args.remake_dir,
                max_dim=target_max_dim(key),
                trim_alpha=(key in TRIM_ALPHA_KEYS),
                staging_dir=staging_dir,
            )
            return key, ok, updated

        new_count = 0
        cached_count = 0
        with ThreadPoolExecutor(max_workers=12) as pool:
            futs = [pool.submit(fetch_one, j) for j in jobs.items()]
            for fut in as_completed(futs):
                key, ok, downloaded = fut.result()
                if ok:
                    record(key, "daoist", f"daoist/{key}.png")
                    if downloaded:
                        new_count += 1
                    else:
                        cached_count += 1
        print(f"[daoist] ready={new_count + cached_count} (updated={new_count}, cached={cached_count})", flush=True)

        # 2e. Fetch Daoist WAV audio clips (BGM + SFX)
        if not args.no_audio:
            def fetch_audio(clip_name: str) -> Tuple[str, bool, bool]:
                ok, updated = sync_remake_file(
                    audio_dir / f"{clip_name}.wav", f"assets/audio/original-v1/{clip_name}.wav", args.remake_dir
                )
                return clip_name, ok, updated

            a_new = 0
            a_cached = 0
            with ThreadPoolExecutor(max_workers=8) as pool:
                futs = [pool.submit(fetch_audio, c) for c in DAOIST_AUDIO_CLIPS]
                for fut in as_completed(futs):
                    cname, ok, downloaded = fut.result()
                    if ok:
                        record(f"audio/{cname}", "daoist", f"audio/{cname}.wav")
                        if downloaded:
                            a_new += 1
                        else:
                            a_cached += 1
            print(f"[audio] ready={a_new + a_cached}/{len(DAOIST_AUDIO_CLIPS)} (updated={a_new}, cached={a_cached})", flush=True)

    # 3. Original DIMG fallback from local effect/*.img, loose object/*/*.img, and data/object.pkg
    #    ONLY decoded when no Daoist replacement exists for that key (exact Daoist-first, Original-fallback rule).
    if args.original_client and args.original_client.is_dir():
        fallback_jobs: List[Tuple[str, Optional[Path], Optional[Tuple[int, int]]]] = []
        seen_fb = set()

        def enqueue_fb(key: str, file_path: Optional[Path] = None, pkg_slice: Optional[Tuple[int, int]] = None) -> None:
            if key in entries_dict or key in seen_fb:
                return
            if args.max_fallback > 0 and len(fallback_jobs) >= args.max_fallback:
                return
            seen_fb.add(key)
            fallback_jobs.append((key, file_path, pkg_slice))

        direct_fallbacks = [
            ("effects/bubble", args.original_client / "effect" / "0.img"),
            ("effects/flame", args.original_client / "effect" / "1.img"),
        ]
        for key, img_path in direct_fallbacks:
            if img_path.is_file():
                enqueue_fb(key, file_path=img_path)

        idx_path = args.original_client / "data" / "object.idx"
        pkg_path = args.original_client / "data" / "object.pkg"
        pkg_bytes: Optional[bytes] = None
        if idx_path.is_file() and pkg_path.is_file():
            pkg_bytes = pkg_path.read_bytes()
            entries = parse_object_idx(idx_path.read_bytes(), len(pkg_bytes))
            pkg_patterns = [
                (re.compile(r"(?:^|\\)mapelem\\.*?elem([0-9]+)_stand\.img$", re.IGNORECASE), "maps/elem_{}"),
                (re.compile(r"(?:^|\\)mapelem\\.*?([0-9]+)\.img$", re.IGNORECASE), "maps/elem_{}"),
                (re.compile(r"(?:^|\\)item\\item([0-9]+)_stand\.img$", re.IGNORECASE), "pickups/scene_{}"),
                (re.compile(r"(?:^|\\)flame\\flame([0-9]+)_stand\.img$", re.IGNORECASE), "effects/flame_{}"),
                (re.compile(r"(?:^|\\)pet\\pet([0-9]+)_stand\.img$", re.IGNORECASE), "pets/pet_{}"),
                (re.compile(r"(?:^|\\)chatbg\\chat([0-9]+)_stand\.img$", re.IGNORECASE), "chatbg/chat_{}"),
            ]
            for name, offset, raw_size, comp_size in entries:
                for pat, fmt in pkg_patterns:
                    m = pat.search(name)
                    if m:
                        enqueue_fb(fmt.format(int(m.group(1))), pkg_slice=(offset, comp_size))
                        break

        map_desc_py = args.original_client / "map" / "mapDesc.py"
        if map_desc_py.is_file():
            try:
                raw_desc = map_desc_py.read_bytes().decode("gb18030", errors="ignore")
                thumb_pat = re.compile(
                    r"^\(\s*([0-9]+)\s*,\s*'[^']+'\s*,\s*'[^']*'\s*,\s*[0-9]+\s*,\s*[0-9]+\s*,\s*[0-9]+\s*,\s*'[^']+\.map'\s*,\s*'([^']+\.img)'",
                    re.MULTILINE,
                )
                for m in thumb_pat.finditer(raw_desc):
                    mid = int(m.group(1))
                    img_file = args.original_client / "map" / m.group(2)
                    if mid > 0 and img_file.is_file():
                        enqueue_fb(f"maps/thumb_{mid}", file_path=img_file)
            except Exception:
                pass

        loose_dirs = [
            (args.original_client / "object" / "pet", re.compile(r"^pet([0-9]+)_stand\.img$", re.IGNORECASE), "pets/pet_{}"),
        ]
        for ldir, pat, fmt in loose_dirs:
            if not ldir.is_dir():
                continue
            for f in sorted(ldir.iterdir()):
                m = pat.match(f.name)
                if m:
                    enqueue_fb(fmt.format(int(m.group(1))), file_path=f)

        def decode_one(job: Tuple[str, Optional[Path], Optional[Tuple[int, int]]]) -> Tuple[str, bool, bool, Optional[Tuple[int, int]]]:
            key, fpath, pslice = job
            dst = orig_dir / f"{key}.png"
            if dst.is_file():
                return key, True, False, read_png_dims(dst)
            try:
                if fpath is not None:
                    raw_img = fpath.read_bytes()
                elif pslice is not None and pkg_bytes is not None:
                    raw_img = zlib.decompress(pkg_bytes[pslice[0] : pslice[0] + pslice[1]])
                else:
                    return key, False, False, None
                decoded = decode_dimg_first_frame_with_dims(raw_img)
                if not decoded:
                    return key, False, False, None
                png, lw, lh = decoded
                dst.parent.mkdir(parents=True, exist_ok=True)
                dst.write_bytes(png)
                return key, True, True, (lw, lh)
            except Exception:
                return key, False, False, None

        fb_new = 0
        fb_cached = 0
        with ThreadPoolExecutor(max_workers=8) as pool:
            futs = [pool.submit(decode_one, j) for j in fallback_jobs]
            for fut in as_completed(futs):
                key, ok, decoded, dims = fut.result()
                if ok:
                    record(key, "original", f"original/{key}.png")
                    if key.startswith("maps/elem_") and dims:
                        eid_str = key.split("maps/elem_", 1)[1]
                        if eid_str not in map_elem_meta and eid_str.isdigit():
                            py_def = map_elem_py_defs.get(int(eid_str), {})
                            map_elem_meta[eid_str] = {
                                "w": dims[0],
                                "h": dims[1],
                                "ox": py_def.get("ox", 0),
                                "oy": py_def.get("oy", 0),
                                "fw": py_def.get("fw", 1),
                                "fh": py_def.get("fh", 1),
                            }
                    if decoded:
                        fb_new += 1
                    else:
                        fb_cached += 1
        print(f"[fallback] ready={fb_new + fb_cached} original DIMG PNGs (decoded={fb_new}, cached={fb_cached}) -> {orig_dir}", flush=True)

    # 4. Write runtime metadata files for Unity 2.5D renderer & animation loader (compact key=val JSON/TSV)
    meta_path = art_out / "map_elem_meta.txt"
    meta_lines = ["# elementId,worldW,worldH,offsetX,offsetY,footW,footH"]
    for eid_str in sorted(map_elem_meta.keys(), key=lambda s: int(s)):
        e = map_elem_meta[eid_str]
        meta_lines.append(f"{eid_str},{e['w']},{e['h']},{e['ox']},{e['oy']},{e['fw']},{e['fh']}")
    meta_path.write_text("\n".join(meta_lines) + "\n", encoding="utf-8")
    print(f"[meta] wrote {len(map_elem_meta)} map element geometry records -> {meta_path}", flush=True)

    motion_path = art_out / "motion_meta.txt"
    m_lines = ["# clipKey,frameCount"]
    for k in sorted(motion_counts.keys()):
        m_lines.append(f"{k},{motion_counts[k]}")
    for cid in sorted(set(creature_ids)):
        m_lines.append(f"creature,{cid}")
    motion_path.write_text("\n".join(m_lines) + "\n", encoding="utf-8")
    print(f"[meta] wrote {len(motion_counts)} motion clips + {len(set(creature_ids))} creatures -> {motion_path}", flush=True)

    manifest_path = art_out / "manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"[done] manifest entries={len(entries_dict)} -> {manifest_path}", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
