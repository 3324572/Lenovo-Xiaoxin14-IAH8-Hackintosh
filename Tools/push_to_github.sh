#!/usr/bin/env bash
# Create/push GitHub repo and publish Release v1.0.0 with pure REST API (Python urllib) + git push.
# Auth options:
#   A) export GH_TOKEN=ghp_xxx   (Personal Access Token with repo scope)
#   B) run with gh CLI installed: script will run `gh auth login` device flow if not logged in, then read `gh auth token`.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

REPO_NAME="${1:-Lenovo-Xiaoxin14-IAH8-Hackintosh}"
VISIBILITY="public"
if [ "${2:-}" = "--private" ]; then VISIBILITY="private"; fi

echo "目标仓库: $REPO_NAME ($VISIBILITY)"

# 1. Obtain token
TOKEN="${GH_TOKEN:-${GITHUB_TOKEN:-}}"
if [ -z "$TOKEN" ]; then
  GH="$(command -v gh || true)"
  if [ -z "$GH" ]; then
    echo "未找到 gh CLI 且未设置 GH_TOKEN。" >&2
    echo "请选择一种方式授权后重跑本脚本：" >&2
    echo "  1) 安装 gh 后重跑本脚本（自动打开设备码 https://github.com/login/device 登录，30 秒）" >&2
    echo "  2) export GH_TOKEN=你的PersonalAccessToken（需 repo 权限）后重跑" >&2
    exit 1
  fi
  if ! "$GH" auth status -h github.com >/dev/null 2>&1; then
    echo "启动 GitHub 设备码登录：终端会出现一次性 user code，请打开 https://github.com/login/device 输入并确认。"
    "$GH" auth login -h github.com -p https -w --skip-ssh-key
  fi
  TOKEN="$("$GH" auth token -h github.com)"
fi

# 2. Verify token and get login
LOGIN="$(python3 - "$TOKEN" << 'PY'
import json, sys, urllib.request
tok = sys.argv[1]
req = urllib.request.Request("https://api.github.com/user", headers={"Authorization": f"Bearer {tok}", "Accept": "application/vnd.github+json", "User-Agent": "wex-repo-publisher"})
with urllib.request.urlopen(req, timeout=30) as r:
    d = json.loads(r.read().decode())
print(d["login"])
PY
)"
echo "GitHub 账号验证通过: $LOGIN"

# 3. Update LICENSE copyright to GitHub login if still default Contributors string
if grep -q "Lenovo-Xiaoxin14-IAH8-Hackintosh Contributors" LICENSE; then
  sed -i.bak "s/Lenovo-Xiaoxin14-IAH8-Hackintosh Contributors/$LOGIN/g" LICENSE
  rm -f LICENSE.bak
  if [ -f LICENSES/MITNC-1.1.txt ] && grep -q "Lenovo-Xiaoxin14-IAH8-Hackintosh Contributors" LICENSES/MITNC-1.1.txt; then
    sed -i.bak "s/Lenovo-Xiaoxin14-IAH8-Hackintosh Contributors/$LOGIN/g" LICENSES/MITNC-1.1.txt
    rm -f LICENSES/MITNC-1.1.txt.bak
  fi
  echo "已将 LICENSE 版权署名设为 $LOGIN"
fi

# 4. Git init / commit (never push without privacy & repo audit passing)
if ! git rev-parse --git-dir >/dev/null 2>&1; then
  git init
fi
if ! git config user.name >/dev/null 2>&1; then git config user.name "$LOGIN"; fi
if ! git config user.email >/dev/null 2>&1; then git config user.email "$LOGIN@users.noreply.github.com"; fi

python3 Scripts/verify_repo.py

git add -A
if ! git diff --cached --quiet; then
  git commit -m "Initial release: XiaoXin 14 IAH8 (83BF) OpenCore EFI, linear guard patch and hardware-locked manager"
fi
git branch -M main

# 5. Ensure repo exists via REST API, then push
python3 - "$TOKEN" "$LOGIN" "$REPO_NAME" "$VISIBILITY" << 'PY'
import json, sys, urllib.error, urllib.request
tok, login, repo, vis = sys.argv[1:5]
headers = {"Authorization": f"Bearer {tok}", "Accept": "application/vnd.github+json", "User-Agent": "wex-repo-publisher"}
url = f"https://api.github.com/repos/{login}/{repo}"
req = urllib.request.Request(url, headers=headers)
try:
    with urllib.request.urlopen(req, timeout=30) as r:
        print("GitHub 仓库已存在，直接推送。")
        sys.exit(0)
except urllib.error.HTTPError as e:
    if e.code != 404:
        raise
payload = json.dumps({"name": repo, "private": vis == "private", "description": "Lenovo XiaoXin 14 IAH8 (83BF / i5-12450H) OpenCore EFI & linear-plane guarded WhateverXe with hardware-locked managers (MITNC-1.1)"}).encode()
creq = urllib.request.Request("https://api.github.com/user/repos", data=payload, headers={**headers, "Content-Type": "application/json"}, method="POST")
with urllib.request.urlopen(creq, timeout=30) as r:
    d = json.loads(r.read().decode())
    print("已创建 GitHub 仓库:", d.get("html_url"))
PY

if ! git remote get-url origin >/dev/null 2>&1; then
  git remote add origin "https://github.com/$LOGIN/$REPO_NAME.git"
else
  git remote set-url origin "https://github.com/$LOGIN/$REPO_NAME.git"
fi

git -c http.extraHeader="Authorization: Bearer $TOKEN" push -u origin main

# 6. Build release zips and create/update v1.0.0 Release with assets
bash Tools/prepare-release.sh

python3 - "$TOKEN" "$LOGIN" "$REPO_NAME" "$ROOT" << 'PY'
import json, sys, urllib.error, urllib.request
from pathlib import Path

tok, login, repo, root = sys.argv[1], sys.argv[2], sys.argv[3], Path(sys.argv[4])
headers = {"Authorization": f"Bearer {tok}", "Accept": "application/vnd.github+json", "User-Agent": "wex-repo-publisher"}
api = f"https://api.github.com/repos/{login}/{repo}"
tag = "v1.0.0"
rel_url = f"{api}/releases/tags/{tag}"
req = urllib.request.Request(rel_url, headers=headers)
try:
    with urllib.request.urlopen(req, timeout=30) as r:
        rel_data = json.loads(r.read().decode())
        print("Release 已存在，更新说明并覆盖资产...")
except urllib.error.HTTPError as e:
    if e.code != 404:
        raise
    body = json.dumps({
        "tag_name": tag, "target_commitish": "main",
        "name": "v1.0.0 — XiaoXin 14 IAH8 (83BF) EFI & Hardware-Locked Managers",
        "body": (root / "Docs" / "RELEASE_NOTES.md").read_text(encoding="utf-8"),
        "draft": False, "prerelease": False,
    }).encode()
    creq = urllib.request.Request(f"{api}/releases", data=body, headers={**headers, "Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(creq, timeout=30) as r:
        rel_data = json.loads(r.read().decode())
        print("已创建 Release:", rel_data.get("html_url"))

rid = rel_data["id"]
rel_id_url = f"{api}/releases/{rid}"
body = json.dumps({"body": (root / "Docs" / "RELEASE_NOTES.md").read_text(encoding="utf-8")}).encode()
urllib.request.urlopen(urllib.request.Request(rel_id_url, data=body, headers={**headers, "Content-Type": "application/json"}, method="PATCH"), timeout=30).read()

# Delete existing assets so we can upload clean ones
with urllib.request.urlopen(urllib.request.Request(f"{rel_id_url}/assets", headers=headers), timeout=30) as r:
    existing = json.loads(r.read().decode())
for a in existing:
    areq = urllib.request.Request(f"{api}/releases/assets/{a['id']}", headers=headers, method="DELETE")
    try:
        urllib.request.urlopen(areq, timeout=30).read()
    except Exception:
        pass

import time
upload_base = f"https://uploads.github.com/repos/{login}/{repo}/releases/{rid}/assets"
for f in sorted((root / "Release").iterdir()):
    if not f.is_file():
        continue
    payload_bytes = f.read_bytes()
    for attempt in range(1, 5):
        try:
            url = f"{upload_base}?name={f.name}"
            ureq = urllib.request.Request(url, data=payload_bytes, headers={**headers, "Content-Type": "application/octet-stream"}, method="POST")
            with urllib.request.urlopen(ureq, timeout=600) as r:
                d = json.loads(r.read().decode())
                print("已上传资产:", d.get("name"), f"{f.stat().st_size/1024/1024:.2f} MB", flush=True)
            break
        except Exception as e:
            print(f"上传 {f.name} 第 {attempt} 次未完成（{type(e).__name__}），清理残留后重试…", flush=True)
            with urllib.request.urlopen(urllib.request.Request(f"{rel_id_url}/assets", headers=headers), timeout=30) as r:
                for a in json.loads(r.read().decode()):
                    if a.get("name") == f.name:
                        try:
                            urllib.request.urlopen(urllib.request.Request(f"{api}/releases/assets/{a['id']}", headers=headers, method="DELETE"), timeout=30).read()
                        except Exception:
                            pass
            if attempt == 4:
                raise
            time.sleep(5 * attempt)
print("全部完成！仓库地址: https://github.com/{}/{}".format(login, repo))
PY
