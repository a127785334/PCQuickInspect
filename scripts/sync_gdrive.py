#!/usr/bin/env python3
"""
電腦維修快檢 PC QuickInspect — Google Drive 同步備份工具（搭配 gdrive CLI）

用途：
  將本專案的原始碼 (Source/)、可攜版執行檔 (Release_Portable/)、
  壓縮檔 (PCQuickInspect_Source_vX.Y.Z.zip / PCQuickInspect_Portable_vX.Y.Z.zip)
  以及 README.md 同步備份至 Google Drive 指定資料夾。

範例：
  python3 scripts/sync_gdrive.py --from-github-release
  python3 scripts/sync_gdrive.py --portable-zip /path/to/PCQuickInspect_Portable_v1.2.1.zip
  python3 scripts/sync_gdrive.py --portable-dir ./Release_Portable
  python3 scripts/sync_gdrive.py --source-only
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

DEFAULT_FOLDER_ID = "17nHdBDx2oL7vHkZ7BnLIY-bhAaZVFCjf"
DEFAULT_REPO = "a127785334/PCQuickInspect"

EXCLUDED_DIRS = {
    ".git",
    "bin",
    "obj",
    ".vs",
    "Release_Portable",
    "dist_packages",
    "__pycache__",
}

EXCLUDED_FILES = {
    ".gdrive_path.local",
    "Thumbs.db",
    "Desktop.ini",
}

EXCLUDED_SUFFIXES = {
    ".zip",
    ".pdb",
    ".user",
    ".suo",
    ".pyc",
}

FOLDER_MIME = "application/vnd.google-apps.folder"


def read_project_version(repo_root: Path) -> str:
    csproj = repo_root / "PCQuickInspect.csproj"
    if not csproj.exists():
        return "1.0.0"
    tree = ET.parse(csproj)
    root = tree.getroot()
    for elem in root.iter():
        tag = elem.tag.split("}")[-1]
        if tag == "Version" and elem.text and elem.text.strip():
            return elem.text.strip()
    return "1.0.0"


def should_include_source(rel_path: Path) -> bool:
    for part in rel_path.parts[:-1]:
        if part in EXCLUDED_DIRS:
            return False
    name = rel_path.name
    if name in EXCLUDED_DIRS or name in EXCLUDED_FILES:
        return False
    if rel_path.suffix.lower() in EXCLUDED_SUFFIXES:
        return False
    return True


def collect_source_files(repo_root: Path) -> list[Path]:
    files: list[Path] = []
    for path in sorted(repo_root.rglob("*")):
        if not path.is_file():
            continue
        rel = path.relative_to(repo_root)
        if should_include_source(rel):
            files.append(rel)
    return files


def build_source_zip(repo_root: Path, files: list[Path], out_zip: Path) -> None:
    with zipfile.ZipFile(out_zip, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for rel in files:
            zf.write(repo_root / rel, arcname=rel.as_posix())


def extract_portable_zip(zip_path: Path, dest_dir: Path) -> None:
    """Safely extract Windows-created portable zip with backslash paths and UTF-8 names."""
    dest_dir.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(zip_path, "r") as zf:
        for info in zf.infolist():
            raw_name = info.filename
            if not (info.flag_bits & 0x800):
                try:
                    raw_name = raw_name.encode("cp437").decode("utf-8")
                except UnicodeDecodeError:
                    try:
                        raw_name = raw_name.encode("cp437").decode("big5")
                    except UnicodeDecodeError:
                        pass
            norm = raw_name.replace("\\", "/").lstrip("/")
            if not norm or norm.endswith("/"):
                continue
            parts = [p for p in norm.split("/") if p not in ("", ".", "..")]
            if not parts:
                continue
            target = dest_dir.joinpath(*parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            with zf.open(info, "r") as src, open(target, "wb") as dst:
                shutil.copyfileobj(src, dst)


def download_portable_from_github(repo: str, version: str, out_dir: Path) -> Path:
    """Download portable release zip from GitHub Releases (matching v<version> or latest)."""
    out_dir.mkdir(parents=True, exist_ok=True)
    tag = f"v{version}"
    cmd = ["gh", "release", "download", tag, "-R", repo, "--pattern", "*.zip", "--dir", str(out_dir)]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        cmd_latest = ["gh", "release", "download", "-R", repo, "--pattern", "*.zip", "--dir", str(out_dir)]
        res = subprocess.run(cmd_latest, capture_output=True, text=True)
        if res.returncode != 0:
            raise RuntimeError(f"無法從 GitHub Release 下載可攜版壓縮檔：\n{res.stderr.strip()}")
    zips = sorted(out_dir.glob("*.zip"))
    if not zips:
        raise RuntimeError("GitHub Release 中找不到 .zip 檔案。")
    return zips[0]


class GDriveClient:
    def __init__(self, delay: float = 0.35, max_retries: int = 6, dry_run: bool = False):
        self.delay = delay
        self.max_retries = max_retries
        self.dry_run = dry_run
        self._dir_cache: dict[str, dict[str, dict]] = {}
        self.stats = {"uploaded": 0, "updated": 0, "skipped": 0, "mkdir": 0}

    def _run(self, args: list[str], expect_json: bool = True):
        cmd = ["gdrive", *args]
        if expect_json and "--json" not in cmd:
            cmd.append("--json")

        for attempt in range(1, self.max_retries + 1):
            res = subprocess.run(cmd, capture_output=True, text=True)
            if res.returncode == 0:
                if self.delay > 0:
                    time.sleep(self.delay)
                out = res.stdout.strip()
                if expect_json and out:
                    try:
                        return json.loads(out)
                    except json.JSONDecodeError:
                        return out
                return out

            err = (res.stderr or "") + "\n" + (res.stdout or "")
            is_rate_limit = any(
                k in err
                for k in ("RATE_LIMIT_EXCEEDED", "rateLimitExceeded", "userRateLimitExceeded", "Error 429", "Quota exceeded")
            )
            if is_rate_limit and attempt < self.max_retries:
                wait = min(60, 4 * attempt)
                print(f"  [限流重試 {attempt}/{self.max_retries}] 等待 {wait} 秒後重試...", file=sys.stderr, flush=True)
                time.sleep(wait)
                continue
            raise RuntimeError(f"指令失敗 ({' '.join(cmd)}):\n{err.strip()}")

        raise RuntimeError(f"超過重試次數：{' '.join(cmd)}")

    def list_folder(self, folder_id: str) -> dict[str, dict]:
        if folder_id in self._dir_cache:
            return self._dir_cache[folder_id]
        data = self._run(["readonly", "ls", folder_id], expect_json=True)
        entries: dict[str, dict] = {}
        if isinstance(data, list):
            for item in data:
                name = item.get("name")
                if name:
                    entries[name] = item
        self._dir_cache[folder_id] = entries
        return entries

    def ensure_folder(self, parent_id: str, name: str) -> str:
        existing = self.list_folder(parent_id).get(name)
        if existing and existing.get("mimeType") == FOLDER_MIME:
            return existing["id"]
        if self.dry_run:
            print(f"  [DRY-RUN] mkdir {name} (parent={parent_id})")
            fake_id = f"dry-folder-{parent_id}-{name}"
            self._dir_cache[parent_id][name] = {"id": fake_id, "name": name, "mimeType": FOLDER_MIME}
            self._dir_cache[fake_id] = {}
            self.stats["mkdir"] += 1
            return fake_id

        data = self._run(["mutate", "mkdir", name, "--parent", parent_id], expect_json=True)
        folder_id = self._extract_id(data)
        self._dir_cache[parent_id][name] = {"id": folder_id, "name": name, "mimeType": FOLDER_MIME}
        self._dir_cache[folder_id] = {}
        self.stats["mkdir"] += 1
        print(f"  [建立資料夾] {name}/ ({folder_id})", flush=True)
        return folder_id

    @staticmethod
    def _extract_id(data) -> str:
        if isinstance(data, dict) and data.get("id"):
            return str(data["id"])
        if isinstance(data, str):
            m = re.search(r'"id"\s*:\s*"([^"]+)"', data)
            if m:
                return m.group(1)
            m = re.search(r"\bID:\s*([A-Za-z0-9_-]+)", data)
            if m:
                return m.group(1)
        raise RuntimeError(f"無法從 gdrive 輸出解析檔案 ID：{data!r}")

    def upsert_file(
        self,
        parent_id: str,
        local_path: Path,
        remote_name: str | None = None,
        skip_same_size: bool = False,
    ) -> str:
        name = remote_name or local_path.name
        local_size = local_path.stat().st_size
        existing = self.list_folder(parent_id).get(name)

        upload_path = local_path
        tmp_copy: Path | None = None
        if remote_name and remote_name != local_path.name:
            tmp_dir = Path(tempfile.mkdtemp(prefix="gdrive_rename_"))
            tmp_copy = tmp_dir / remote_name
            shutil.copy2(local_path, tmp_copy)
            upload_path = tmp_copy

        try:
            if existing and existing.get("mimeType") != FOLDER_MIME:
                remote_size = int(existing.get("size") or -1)
                if skip_same_size and remote_size == local_size:
                    self.stats["skipped"] += 1
                    print(f"  [略過未變更] {name} ({local_size} B)", flush=True)
                    return existing["id"]
                if self.dry_run:
                    print(f"  [DRY-RUN] update {name} ({existing['id']})")
                    self.stats["updated"] += 1
                    return existing["id"]
                self._run(["mutate", "update", existing["id"], str(upload_path)], expect_json=True)
                existing["size"] = str(local_size)
                self.stats["updated"] += 1
                print(f"  [更新檔案] {name} ({local_size:,} B)", flush=True)
                return existing["id"]

            if self.dry_run:
                print(f"  [DRY-RUN] upload {name} -> parent={parent_id}")
                self.stats["uploaded"] += 1
                return f"dry-file-{name}"

            data = self._run(["mutate", "upload", str(upload_path), "--parent", parent_id], expect_json=True)
            file_id = self._extract_id(data)
            self._dir_cache[parent_id][name] = {
                "id": file_id,
                "name": name,
                "mimeType": "application/octet-stream",
                "size": str(local_size),
            }
            self.stats["uploaded"] += 1
            print(f"  [上傳檔案] {name} ({local_size:,} B)", flush=True)
            return file_id
        finally:
            if tmp_copy is not None:
                shutil.rmtree(tmp_copy.parent, ignore_errors=True)

    def sync_directory(self, local_dir: Path, rel_files: list[Path], remote_folder_id: str, skip_same_size: bool = False) -> None:
        folder_map: dict[str, str] = {"": remote_folder_id}
        for rel in rel_files:
            parts = rel.parts
            cur_key = ""
            parent_id = remote_folder_id
            for part in parts[:-1]:
                next_key = f"{cur_key}/{part}" if cur_key else part
                if next_key not in folder_map:
                    folder_map[next_key] = self.ensure_folder(parent_id, part)
                parent_id = folder_map[next_key]
                cur_key = next_key
            self.upsert_file(parent_id, local_dir / rel, skip_same_size=skip_same_size)


def main() -> int:
    parser = argparse.ArgumentParser(description="同步 PCQuickInspect 程式碼與可攜版執行檔至 Google Drive")
    parser.add_argument("--folder-id", default=os.environ.get("GDRIVE_FOLDER_ID", DEFAULT_FOLDER_ID), help="目標 Google Drive 資料夾 ID")
    parser.add_argument("--repo", default=DEFAULT_REPO, help="GitHub 倉庫 (owner/repo)，搭配 --from-github-release 使用")
    parser.add_argument("--portable-zip", type=Path, help="本機已下載或編譯好的可攜版 zip 路徑")
    parser.add_argument("--portable-dir", type=Path, help="本機已編譯好的 Release_Portable 資料夾路徑")
    parser.add_argument("--from-github-release", action="store_true", help="自動從 GitHub Release 下載最新可攜版 zip")
    parser.add_argument("--source-only", action="store_true", help="只同步原始碼、原始碼 zip 與 README.md")
    parser.add_argument("--skip-same-size-binaries", action="store_true", help="可攜版檔案若大小與雲端相同則略過更新")
    parser.add_argument("--delay", type=float, default=0.35, help="每次 API 呼叫間隔秒數（避免觸發限流）")
    parser.add_argument("--dry-run", action="store_true", help="預覽將執行的動作，不實際上傳")
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parent.parent
    version = read_project_version(repo_root)
    print(f"=== PC QuickInspect v{version} Google Drive 同步開始 ===", flush=True)
    print(f"專案根目錄：{repo_root}", flush=True)
    print(f"Google Drive 資料夾 ID：{args.folder_id}", flush=True)

    client = GDriveClient(delay=args.delay, dry_run=args.dry_run)

    with tempfile.TemporaryDirectory(prefix="pcqi_gdrive_sync_") as tmp:
        tmp_path = Path(tmp)

        # 1. 整理原始碼清單並打包 Source zip
        source_files = collect_source_files(repo_root)
        source_zip = tmp_path / f"PCQuickInspect_Source_v{version}.zip"
        build_source_zip(repo_root, source_files, source_zip)
        print(f"\n[1/4] 原始碼共 {len(source_files)} 個檔案，已打包 {source_zip.name}", flush=True)

        # 2. 更新根目錄 README.md 與 Source zip
        print("\n[2/4] 同步根目錄說明檔與原始碼壓縮檔...", flush=True)
        readme = repo_root / "README.md"
        if readme.exists():
            client.upsert_file(args.folder_id, readme)
        client.upsert_file(args.folder_id, source_zip)

        # 3. 同步展開後的 Source/ 資料夾
        print("\n[3/4] 同步原始碼資料夾 Source/ ...", flush=True)
        source_folder_id = client.ensure_folder(args.folder_id, "Source")
        client.sync_directory(repo_root, source_files, source_folder_id, skip_same_size=False)

        # 4. 同步可攜版執行檔 (Release_Portable/ 與 Portable zip)
        if not args.source_only:
            portable_zip_path: Path | None = None
            portable_dir_path: Path | None = None

            if args.portable_dir and args.portable_dir.exists():
                portable_dir_path = args.portable_dir
                portable_zip_path = tmp_path / f"PCQuickInspect_Portable_v{version}.zip"
                with zipfile.ZipFile(portable_zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
                    for p in sorted(portable_dir_path.rglob("*")):
                        if p.is_file():
                            zf.write(p, arcname=p.relative_to(portable_dir_path).as_posix())
            elif args.portable_zip and args.portable_zip.exists():
                portable_zip_path = args.portable_zip
                portable_dir_path = tmp_path / "Release_Portable"
                extract_portable_zip(portable_zip_path, portable_dir_path)
            elif args.from_github_release:
                print("\n[4/4] 從 GitHub Release 下載可攜版執行檔...", flush=True)
                portable_zip_path = download_portable_from_github(args.repo, version, tmp_path / "gh_dl")
                portable_dir_path = tmp_path / "Release_Portable"
                extract_portable_zip(portable_zip_path, portable_dir_path)
            else:
                default_portable = repo_root / "Release_Portable"
                if default_portable.exists():
                    portable_dir_path = default_portable
                    portable_zip_path = tmp_path / f"PCQuickInspect_Portable_v{version}.zip"
                    with zipfile.ZipFile(portable_zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
                        for p in sorted(portable_dir_path.rglob("*")):
                            if p.is_file():
                                zf.write(p, arcname=p.relative_to(portable_dir_path).as_posix())

            if portable_dir_path and portable_zip_path:
                portable_files = [
                    p.relative_to(portable_dir_path)
                    for p in sorted(portable_dir_path.rglob("*"))
                    if p.is_file()
                ]
                print(f"\n[4/4] 同步可攜版執行檔（{len(portable_files)} 個檔案 + 壓縮檔）...", flush=True)
                client.upsert_file(
                    args.folder_id,
                    portable_zip_path,
                    remote_name=f"PCQuickInspect_Portable_v{version}.zip",
                    skip_same_size=args.skip_same_size_binaries,
                )
                portable_folder_id = client.ensure_folder(args.folder_id, "Release_Portable")
                client.sync_directory(
                    portable_dir_path,
                    portable_files,
                    portable_folder_id,
                    skip_same_size=args.skip_same_size_binaries,
                )
            else:
                print("\n[4/4] 未提供可攜版執行檔（可使用 --from-github-release 或 --portable-zip），已略過。", flush=True)

    print("\n=== 同步完成 ===", flush=True)
    print(
        f"新增資料夾：{client.stats['mkdir']} | 新上傳：{client.stats['uploaded']} | "
        f"原地更新：{client.stats['updated']} | 略過：{client.stats['skipped']}",
        flush=True,
    )
    print(f"Google Drive 連結：https://drive.google.com/drive/folders/{args.folder_id}", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
