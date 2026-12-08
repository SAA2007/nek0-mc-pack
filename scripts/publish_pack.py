#!/usr/bin/env python3
"""Generate configs/manifests/endpoints for SAA2007/nek0-mc-pack and optionally publish to GitHub."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

PACK_REPO_ROOT = Path(__file__).resolve().parent.parent
MC_VANILLA_DIR = Path(r"C:\Users\SAA\.gemini\antigravity\scratch\mc-vanilla")
CACHE_DIR = MC_VANILLA_DIR / "cache"
SHADERPACKS_DIR = CACHE_DIR / "shaderpacks"

sys.path.insert(0, str(MC_VANILLA_DIR / "scripts"))
import build_modpacks as bm  # noqa: E402

REPO_SLUG = "SAA2007/nek0-mc-pack"
RAW_BASE = f"https://raw.githubusercontent.com/{REPO_SLUG}/main"
JSDELIVR_BASE = f"https://cdn.jsdelivr.net/gh/{REPO_SLUG}@main"
ASSETS_TAG = "pack-assets"
UPDATER_VERSION = "2.0.0"
UPDATER_TAG = f"updater-v{UPDATER_VERSION}"


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def sha1_file(path: Path) -> str:
    h = hashlib.sha1()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def lookup_modrinth_urls(jar_paths: list[Path]) -> dict[str, str]:
    """Query Modrinth /v2/version_files in batch by SHA-1 hash."""
    sha1_to_path = {sha1_file(p): p for p in jar_paths}
    payload = json.dumps({
        "hashes": list(sha1_to_path.keys()),
        "algorithm": "sha1",
    }).encode("utf-8")
    req = urllib.request.Request(
        "https://api.modrinth.com/v2/version_files",
        data=payload,
        headers={
            "Content-Type": "application/json",
            "User-Agent": "nek0-mc-pack-publisher/1.0",
        },
        method="POST",
    )
    resolved: dict[str, str] = {}
    last_err: Exception | None = None
    for attempt in range(3):
        try:
            with urllib.request.urlopen(req, timeout=30) as resp:
                data = json.loads(resp.read().decode("utf-8"))
            last_err = None
            break
        except Exception as exc:
            last_err = exc
    if last_err is not None:
        raise last_err
    for sha1_hex, ver_obj in data.items():
        p = sha1_to_path.get(sha1_hex)
        if not p:
            continue
        files = ver_obj.get("files", [])
        chosen = None
        for f in files:
            if f.get("hashes", {}).get("sha1") == sha1_hex:
                chosen = f
                break
        if not chosen and files:
            chosen = files[0]
        if chosen and chosen.get("url"):
            resolved[p.name] = chosen["url"]
    return resolved


def detect_pi_eth0_ip(fallback: str) -> str:
    try:
        sys.path.insert(0, r"C:\Users\SAA\.gemini\config\skills\nek0-router-ops\scripts")
        import pi_exec  # type: ignore

        c = pi_exec.connect_pi()
        _, o, _ = c.exec_command("ip -4 -o addr show dev eth0 | awk '{print $4}' | cut -d/ -f1")
        ip = o.read().decode("utf-8").strip().splitlines()[0].strip()
        c.close()
        if ip:
            return ip
    except Exception:
        pass
    return fallback


def write_managed_configs() -> dict[str, Path]:
    cfg_root = PACK_REPO_ROOT / "configs"
    (cfg_root / "friends").mkdir(parents=True, exist_ok=True)
    (cfg_root / "rtx").mkdir(parents=True, exist_ok=True)

    se_path = cfg_root / "sodium-extra-options.json"
    se_path.write_bytes((json.dumps(bm.SODIUM_EXTRA_OPTIONS, indent=2) + "\n").encode("utf-8"))

    fr_opts = cfg_root / "friends" / "yosbr-options.txt"
    fr_opts.write_bytes(("\n".join(bm.COMMON_OPTIONS_LINES) + "\n").encode("utf-8"))

    rtx_opts = cfg_root / "rtx" / "yosbr-options.txt"
    rtx_opts.write_bytes(
        ("\n".join(bm.COMMON_OPTIONS_LINES + bm.RTX_EXTRA_OPTIONS_LINES) + "\n").encode("utf-8")
    )

    iris_path = cfg_root / "rtx" / "iris.properties"
    iris_path.write_bytes(bm.IRIS_PROPERTIES.replace("\r\n", "\n").encode("utf-8"))

    return {
        "sodium_extra": se_path,
        "friends_yosbr_options": fr_opts,
        "rtx_yosbr_options": rtx_opts,
        "rtx_iris_props": iris_path,
    }


def gh_release_asset_url(tag: str, filename: str) -> str:
    return f"https://github.com/{REPO_SLUG}/releases/download/{tag}/{filename}"


def make_repo_urls(rel_repo_path: str) -> list[str]:
    return [f"{RAW_BASE}/{rel_repo_path}", f"{JSDELIVR_BASE}/{rel_repo_path}"]


def build_manifest_and_endpoints(uni_ip: str) -> tuple[list[Path], Path]:
    cfg_paths = write_managed_configs()

    all_jar_names = bm.FRIENDS_JARS + bm.RTX_EXTRA_JARS
    all_jar_paths = [CACHE_DIR / j for j in all_jar_names]
    for p in all_jar_paths:
        if not p.is_file():
            raise FileNotFoundError(f"Missing jar in cache: {p}")

    mr_urls: dict[str, str] = {}
    existing_manifest_path = PACK_REPO_ROOT / "manifest.json"
    sha_to_mr: dict[str, str] = {}
    if existing_manifest_path.is_file():
        try:
            old_m = json.loads(existing_manifest_path.read_text(encoding="utf-8"))
            for prof in old_m.get("profiles", {}).values():
                for fe in prof.get("files", []):
                    u0 = (fe.get("urls") or [""])[0]
                    if u0.startswith("https://cdn.modrinth.com/") and fe.get("sha256"):
                        sha_to_mr[fe["sha256"]] = u0
        except Exception:
            pass
    unresolved_paths = []
    for p in all_jar_paths:
        s = sha256_file(p)
        if s in sha_to_mr:
            mr_urls[p.name] = sha_to_mr[s]
        else:
            unresolved_paths.append(p)
    if unresolved_paths:
        mr_urls.update(lookup_modrinth_urls(unresolved_paths))
    release_assets: list[Path] = []

    def jar_entry(jar_name: str) -> dict:
        p = CACHE_DIR / jar_name
        urls = []
        if jar_name in mr_urls:
            urls.append(mr_urls[jar_name])
        else:
            release_assets.append(p)
            urls.append(gh_release_asset_url(ASSETS_TAG, jar_name))
        return {
            "path": f"mods/{jar_name}",
            "sha256": sha256_file(p),
            "size": p.stat().st_size,
            "mode": "sync",
            "urls": urls,
        }

    def config_entry(dest_rel: str, src_path: Path, repo_rel: str, mode: str, config_id: str = "") -> dict:
        d = {
            "path": dest_rel,
            "sha256": sha256_file(src_path),
            "size": src_path.stat().st_size,
            "mode": mode,
            "urls": make_repo_urls(repo_rel),
        }
        if config_id:
            d["config_id"] = config_id
        return d

    friends_files = [jar_entry(j) for j in bm.FRIENDS_JARS] + [
        config_entry(
            "config/sodium-extra-options.json",
            cfg_paths["sodium_extra"],
            "configs/sodium-extra-options.json",
            mode="once",
            config_id="sodium-extra-fps-v1",
        ),
        config_entry(
            "config/yosbr/options.txt",
            cfg_paths["friends_yosbr_options"],
            "configs/friends/yosbr-options.txt",
            mode="if_missing",
        ),
    ]

    rtx_files = [jar_entry(j) for j in all_jar_names]
    for sp in bm.SHADERPACK_FILES:
        sp_path = SHADERPACKS_DIR / sp
        if not sp_path.is_file():
            raise FileNotFoundError(f"Missing shaderpack: {sp_path}")
        release_assets.append(sp_path)
        rtx_files.append({
            "path": f"shaderpacks/{sp}",
            "sha256": sha256_file(sp_path),
            "size": sp_path.stat().st_size,
            "mode": "sync",
            "urls": [gh_release_asset_url(ASSETS_TAG, sp)],
        })

    rtx_files.extend([
        config_entry(
            "config/sodium-extra-options.json",
            cfg_paths["sodium_extra"],
            "configs/sodium-extra-options.json",
            mode="once",
            config_id="sodium-extra-fps-v1",
        ),
        config_entry(
            "config/yosbr/options.txt",
            cfg_paths["rtx_yosbr_options"],
            "configs/rtx/yosbr-options.txt",
            mode="if_missing",
        ),
        config_entry(
            "config/yosbr/config/iris.properties",
            cfg_paths["rtx_iris_props"],
            "configs/rtx/iris.properties",
            mode="if_missing",
        ),
    ])

    updater_exe = PACK_REPO_ROOT / "dist" / "nek0-updater.exe"
    if not updater_exe.is_file():
        raise FileNotFoundError(f"Missing compiled updater: {updater_exe}")

    fabric_ver_json = PACK_REPO_ROOT / "configs" / "fabric-loader-0.20.1-1.21.1.json"
    if not fabric_ver_json.is_file():
        raise FileNotFoundError(f"Missing Fabric version JSON: {fabric_ver_json}")

    manifest = {
        "schema_version": 1,
        "pack_version": "2026.12.08-2",
        "minecraft": "1.21.1",
        "fabric_loader_min": "0.18.0",
        "fabric_loader_recommended": "0.20.1",
        "fabric_version_json": {
            "id": "fabric-loader-0.20.1-1.21.1",
            "sha256": sha256_file(fabric_ver_json),
            "size": fabric_ver_json.stat().st_size,
            "urls": make_repo_urls("configs/fabric-loader-0.20.1-1.21.1.json"),
        },
        "updater": {
            "version": UPDATER_VERSION,
            "sha256": sha256_file(updater_exe),
            "size": updater_exe.stat().st_size,
            "urls": [
                gh_release_asset_url(UPDATER_TAG, "nek0-updater.exe"),
                f"https://github.com/{REPO_SLUG}/releases/latest/download/nek0-updater.exe",
            ],
        },
        "profiles": {
            "friends": {
                "name": "Friends (i5/i7 Integrated GPU)",
                "files": friends_files,
            },
            "rtx": {
                "name": "Special RTX (Shaders + Distant Horizons)",
                "files": rtx_files,
            },
        },
    }

    endpoints = {
        "schema_version": 1,
        "f06_host": "10.42.0.1",
        "f06_port": 25565,
        "uni_host": uni_ip,
        "uni_port": 25565,
        "proxy_host": "mcgraw-necessary.tun.ply.gg",
        "proxy_port": 25565,
        "voicechat_host": "mcgraw-rated.tun.ply.gg:43134",
        "transports": [
            {"id": "f06", "label": "F-06 Wi-Fi Direct", "host": "10.42.0.1", "port": 25565},
            {"id": "uni", "label": "Uni Direct (Campus LAN)", "host": uni_ip, "port": 25565},
            {"id": "playit", "label": "Outside Uni (Proxy)", "host": "mcgraw-necessary.tun.ply.gg", "port": 25565},
        ],
    }

    (PACK_REPO_ROOT / "manifest.json").write_bytes((json.dumps(manifest, indent=2) + "\n").encode("utf-8"))
    (PACK_REPO_ROOT / "endpoints.json").write_bytes((json.dumps(endpoints, indent=2) + "\n").encode("utf-8"))

    # Deduplicate release assets while preserving order
    seen = set()
    unique_assets = []
    for a in release_assets:
        if a not in seen:
            seen.add(a)
            unique_assets.append(a)

    matched_mr = sum(1 for j in all_jar_names if j in mr_urls)
    print(f"Resolved {matched_mr}/{len(all_jar_names)} jars via Modrinth CDN; {len(unique_assets)} GitHub Release assets queued.")
    return unique_assets, updater_exe


def run_cmd(cmd: list[str], cwd: Path | None = None, check: bool = True) -> subprocess.CompletedProcess:
    print("+", " ".join(cmd))
    return subprocess.run(cmd, cwd=str(cwd) if cwd else None, check=check)


def ensure_release(tag: str, title: str, notes: str, files: list[Path], latest: bool) -> None:
    view = subprocess.run(["gh", "release", "view", tag, "--repo", REPO_SLUG], capture_output=True)
    if view.returncode == 0:
        if files:
            run_cmd(["gh", "release", "upload", tag, "--repo", REPO_SLUG, "--clobber", *[str(f) for f in files]])
    else:
        cmd = ["gh", "release", "create", tag, "--repo", REPO_SLUG, "--title", title, "--notes", notes]
        if not latest:
            cmd.append("--latest=false")
        cmd.extend(str(f) for f in files)
        run_cmd(cmd)


def publish(assets: list[Path], updater_exe: Path) -> None:
    # 1. Commit & push repo changes first so tags/releases target main cleanly
    run_cmd(["git", "add", "-A"], cwd=PACK_REPO_ROOT)
    st = subprocess.run(["git", "status", "--porcelain"], cwd=str(PACK_REPO_ROOT), capture_output=True, text=True)
    if st.stdout.strip():
        run_cmd(["git", "commit", "-m", "Update nek0-mc-pack manifest, endpoints, and updater"], cwd=PACK_REPO_ROOT)

    pushed = False
    for attempt in range(4):
        cmd = (
            ["git", "push", "-u", "origin", "main"]
            if attempt % 2 == 0
            else ["git", "-c", "http.sslBackend=openssl", "push", "-u", "origin", "main"]
        )
        push_res = subprocess.run(cmd, cwd=str(PACK_REPO_ROOT))
        if push_res.returncode == 0:
            pushed = True
            break
        time.sleep(2)
    if not pushed:
        raise RuntimeError("git push failed after 4 attempts")

    # 2. Upload pack-assets and updater release
    if assets:
        ensure_release(
            ASSETS_TAG,
            "nek0 Vanilla+ Pack Assets",
            "Shaderpacks and jars not mirrored on Modrinth CDN.",
            assets,
            latest=False,
        )
    ensure_release(
        UPDATER_TAG,
        f"nek0-updater v{UPDATER_VERSION}",
        "Self-updating Windows client syncer for nek0 Vanilla+ SMP.",
        [updater_exe],
        latest=True,
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--uni-ip", default="", help="Override Pi eth0 IP")
    parser.add_argument("--publish", action="store_true", help="Commit, push, and upload GitHub Releases")
    args = parser.parse_args()

    fallback_ip = "10.1.186.53"
    ep_file = PACK_REPO_ROOT / "endpoints.json"
    if ep_file.is_file():
        try:
            fallback_ip = json.loads(ep_file.read_text(encoding="utf-8")).get("uni_host", fallback_ip)
        except Exception:
            pass
    uni_ip = args.uni_ip or detect_pi_eth0_ip(fallback_ip)
    print(f"Using Uni Direct IP: {uni_ip}")

    assets, updater_exe = build_manifest_and_endpoints(uni_ip)
    if args.publish:
        publish(assets, updater_exe)


if __name__ == "__main__":
    main()
