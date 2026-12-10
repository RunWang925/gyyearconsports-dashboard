#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""DashboardKiosk 一键发版脚本

固化 2026-12-10 实测通过的流程，专门解决 GitHub 在国内被 DNS 污染 / 直连阻断的问题。

关键规则（改脚本前务必先读）：
  1. 代码与 tag 推送：走 SSH over 443 —— 依赖 ~/.ssh/config 里
     `Host github.com -> HostName ssh.github.com / Port 443 / IdentityFile <deploy key>`，
     因此 git remote 用 `git@github.com:RunWang925/gyyearconsports-dashboard.git`。
     这条通道不依赖 Clash 是否开启、也不需要全局模式。
  2. API 操作（建 Release / 查资产 / 删资产）：api.github.com 通常可直连，失败时自动落 socks5h 代理。
  3. 上传资产（本脚本的核心坑）：必须用 `-x socks5h://127.0.0.1:7897`。
     socks5h 表示"域名交给代理端解析"，Clash 才能用真实 IP 并命中
     `DOMAIN-SUFFIX,github.com,🚀 节点选择` 规则；
     若用 `-x http://...`，curl 会先用本地被污染的 DNS 解析出错误 IP，
     Clash 只拿到 IP、匹配不到域名规则，直接失败（就是 2026-12-10 卡了很久的原因）。
  4. 绝不能删除历史 Release / tag（用户 2026-12-09 定的规则：全部保留，除非用户明确要求删）。

用法：
    python devtools/release.py --version 2.2.10 --notes "修复内容一句话"
    python devtools/release.py --version 2.2.10 --notes-file notes.txt
    python devtools/release.py --version 2.2.10 --notes "..." --dry-run   # 只打印计划，不改任何东西

前置条件：
    - 已在 csproj / setup.iss / update.json 里把版本号改成目标版本
    - 已编译并打出安装包 installer/意尔康大屏程序安装包-<ver>.exe
    - 已复制成 DashboardKiosk-Setup-<ver>.exe（英文名，用于 Release 资产）
"""

import argparse
import json
import os
import subprocess
import sys

REPO = "RunWang925/gyyearconsports-dashboard"
PROXY = "socks5h://127.0.0.1:7897"
ASSET_PREFIX = "DashboardKiosk-Setup-"

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)


def run(cmd, cwd=ROOT, check=True, capture=True, timeout=600):
    """执行命令，返回 (code, stdout, stderr)。"""
    proc = subprocess.run(
        cmd, cwd=cwd, timeout=timeout,
        stdout=subprocess.PIPE if capture else None,
        stderr=subprocess.PIPE if capture else None,
        shell=isinstance(cmd, str),
    )
    out = (proc.stdout or b"").decode("utf-8", "replace")
    err = (proc.stderr or b"").decode("utf-8", "replace")
    if check and proc.returncode != 0:
        raise RuntimeError(f"命令失败({proc.returncode}): {cmd}\n{err or out}")
    return proc.returncode, out, err


def get_token():
    """从 Git Credential Manager 取 GitHub token（需 repo 权限）。"""
    # git credential fill 需要从 stdin 喂协议信息，不能直接调用（会挂起）
    proc = subprocess.run(
        "printf 'protocol=https\\nhost=github.com\\n\\n' | git credential fill",
        shell=True, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=60,
    )
    text = proc.stdout.decode("utf-8", "replace")
    for line in text.splitlines():
        if line.startswith("password="):
            return line[len("password="):].strip()
    raise RuntimeError("取不到 GitHub token（git credential fill 失败），请先执行一次 git push 让凭据进入管理器")


def curl_api(method, url, token, data=None, extra=None, timeout=120, want_proxy=False):
    """调用 GitHub API，先直连、失败自动重试 socks5h 代理。"""
    base = ["curl", "-sS", "-X", method, "-H", f"Authorization: Bearer {token}",
            "-H", "Accept: application/vnd.github+json"]
    if data is not None:
        base += ["-d", data, "-H", "Content-Type: application/json"]
    if extra:
        base += extra

    attempts = [True, False] if not want_proxy else [False, True]
    last = ""
    for direct in attempts:
        cmd = list(base) + (["--noproxy", "*"] if direct else ["-x", PROXY])
        cmd += ["-m", str(timeout), url]
        proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout + 30)
        body = proc.stdout.decode("utf-8", "replace")
        if proc.returncode == 0 and body.strip():
            return body
        last = body or proc.stderr.decode("utf-8", "replace")
    raise RuntimeError(f"API 调用失败: {method} {url}\n{last[:400]}")


def curl_upload(url, filepath, token, timeout=1800):
    """上传 Release 资产：必须走 socks5h（见文件头规则 3）。"""
    attempts = [["-x", PROXY], ["--noproxy", "*"]]
    last = ""
    for proxy_args in attempts:
        cmd = ["curl", "-sS", *proxy_args, "-X", "POST",
               "-H", f"Authorization: Bearer {token}",
               "-H", "Accept: application/vnd.github+json",
               "-H", "Content-Type: application/octet-stream",
               "-T", filepath, "-m", str(timeout), "-w", "\n__HTTP__%{http_code}",
               url]
        proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout + 120)
        body = proc.stdout.decode("utf-8", "replace")
        tail = body.rsplit("__HTTP__", 1)
        code = tail[1].strip() if len(tail) == 2 else ""
        if code in ("201", "200"):
            return body
        last = f"HTTP {code or '?'} | {body[:300]}"
    raise RuntimeError(f"上传失败: {filepath}\n{last}")


def main():
    ap = argparse.ArgumentParser(description="DashboardKiosk 一键发版")
    ap.add_argument("--version", required=True, help="目标版本，如 2.2.10")
    ap.add_argument("--notes", help="Release 说明")
    ap.add_argument("--notes-file", help="从文件读取 Release 说明")
    ap.add_argument("--skip-build", action="store_true", help="跳过编译与打包（已有产物时用）")
    ap.add_argument("--dry-run", action="store_true", help="只打印计划，不执行")
    args = ap.parse_args()

    ver = args.version.strip().lstrip("vV")
    tag = "v" + ver
    asset_name = ASSET_PREFIX + ver + ".exe"
    asset_path = os.path.join(ROOT, asset_name)

    notes = args.notes or ""
    if args.notes_file:
        with open(args.notes_file, encoding="utf-8") as f:
            notes = f.read().strip()
    if not notes:
        sys.exit("必须提供 --notes 或 --notes-file")

    print(f"=== 发版计划 ===")
    print(f"  仓库   : {REPO}")
    print(f"  版本   : {ver}  (tag {tag})")
    print(f"  资产   : {asset_name}")
    print(f"  说明   : {notes[:60]}{'...' if len(notes) > 60 else ''}")
    if args.dry_run:
        print("  [dry-run] 不执行任何改动")
        return

    # ---------- 0. 前置校验 ----------
    if not args.skip_build:
        print("\n[1/7] 编译…")
        run([os.path.join(os.environ.get("USERPROFILE", ""), ".dotnet", "dotnet.exe"),
             "build", "-c", "Release", "--nologo"] if os.path.exists(
                 os.path.join(os.environ.get("USERPROFILE", ""), ".dotnet", "dotnet.exe"))
            else ["dotnet", "build", "-c", "Release", "--nologo"])
        print("[2/7] 打安装包…")
        iscc = r"C:\Program Files\Inno Setup 7\ISCC.exe"
        if not os.path.exists(iscc):
            iscc = r"C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
        run([iscc, "setup.iss"])  # 注意：Inno Setup 7 不接受 /Q（会被当成第二个脚本名而报错）
        src = os.path.join(ROOT, "installer", f"意尔康大屏程序安装包-{ver}.exe")
        if not os.path.exists(src):
            sys.exit(f"安装包未生成: {src}")
        import shutil
        shutil.copy2(src, asset_path)
        print(f"      产物: {asset_path}")
    else:
        print("\n[1/7] 跳过编译打包")

    if not os.path.exists(asset_path):
        sys.exit(f"资产不存在: {asset_path}（先编译打包，或确认文件名）")
    size = os.path.getsize(asset_path)
    print(f"      资产大小: {size:,} 字节")

    # ---------- 提交与 tag ----------
    print("\n[3/7] 提交代码并打 tag…")
    _, status, _ = run(["git", "status", "--short"])
    if status.strip():
        # 显式排除安装包产物（几十 MB，只走 Release，绝不入库）
        run(["git", "add", "-A", "--", ".", ":(exclude)*.exe"])
        run(["git", "commit", "-m", f"{tag}：{notes.splitlines()[0]}"])
        print("      已提交")
    else:
        print("      工作区干净，跳过提交")
    _, taglist, _ = run(["git", "tag", "-l", tag])
    if taglist.strip():
        print(f"      tag {tag} 已存在")
    else:
        run(["git", "tag", "-a", tag, "-m", f"{tag} {notes.splitlines()[0]}"])
        print(f"      已打 tag {tag}")

    # ---------- 推送（SSH over 443） ----------
    print("\n[4/7] 推送 main 与 tag（SSH over 443）…")
    run(["git", "push", "origin", "main"])
    run(["git", "push", "origin", tag])
    print("      推送完成")

    # ---------- Release ----------
    token = get_token()
    print("\n[5/7] 创建 / 复用 Release…")
    raw = curl_api("GET", f"https://api.github.com/repos/{REPO}/releases/tags/{tag}", token)
    try:
        rel = json.loads(raw)
    except Exception:
        rel = {}
    if rel.get("id"):
        rel_id = rel["id"]
        print(f"      Release 已存在 id={rel_id}")
    else:
        body = json.dumps({"tag_name": tag, "name": tag, "body": notes,
                           "draft": False, "prerelease": False}, ensure_ascii=False)
        rel = json.loads(curl_api("POST", f"https://api.github.com/repos/{REPO}/releases", token, data=body))
        rel_id = rel["id"]
        print(f"      Release 已创建 id={rel_id}")

    # ---------- 上传资产 ----------
    print("\n[6/7] 上传资产…")
    cur = json.loads(curl_api("GET", f"https://api.github.com/repos/{REPO}/releases/{rel_id}", token))
    for a in cur.get("assets", []):
        if a["name"] == asset_name:
            print(f"      删除旧同名资产 {a['name']} (id={a['id']})")
            curl_api("DELETE", f"https://api.github.com/repos/{REPO}/releases/assets/{a['id']}", token)
    url = (f"https://uploads.github.com/repos/{REPO}/releases/{rel_id}/assets"
           f"?name={asset_name}")
    curl_upload(url, asset_path, token)
    print("      上传完成")

    # ---------- 校验 ----------
    print("\n[7/7] 校验…")
    final = json.loads(curl_api("GET", f"https://api.github.com/repos/{REPO}/releases/{rel_id}", token))
    ok = False
    for a in final.get("assets", []):
        if a["name"] == asset_name:
            print(f"      资产 {a['name']}: {a['size']:,} B / state={a['state']}")
            ok = a["state"] == "uploaded" and a["size"] == size
    if not ok:
        sys.exit("校验失败：资产大小或状态不符")

    dl = f"https://github.com/{REPO}/releases/download/{tag}/{asset_name}"
    print(f"\n✅ 发版完成：{tag}")
    print(f"   下载地址: {dl}")
    print(f"   请确认 update.json 的 latest={ver} 且 downloadUrl 指向该资产（已提交的话远端即为最新）")


if __name__ == "__main__":
    main()
