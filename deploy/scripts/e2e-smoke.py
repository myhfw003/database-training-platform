#!/usr/bin/env python3
"""前端端到端冒烟（公测 P1）：用 Playwright Chromium 登录并走查核心页面，断言关键文案与无控制台错误。

前置：
  1. 平台已启动；本脚本通过 BASE_URL 访问前端（同源 /api 反代到 API）。
  2. pip install playwright && playwright install chromium
用法：
  ADMIN_USER=admin ADMIN_PASSWORD=Admin12345 BASE_URL=http://127.0.0.1 python3 deploy/scripts/e2e-smoke.py
"""
import os
import sys
from playwright.sync_api import sync_playwright

BASE = os.environ.get("BASE_URL", "http://127.0.0.1").rstrip("/")
USER = os.environ.get("ADMIN_USER", "admin")
PASSWORD = os.environ.get("ADMIN_PASSWORD")
if not PASSWORD:
    sys.exit("请设置 ADMIN_PASSWORD")

PAGES = [
    ("/", ["场景", "实验"]),
    ("/admin/settings", ["上传任务包需管理员审核", "Worker 并发上限"]),
    ("/admin/status", ["系统状态"]),
    ("/admin/labs", ["实验包列表", "审核"]),
    ("/publish", ["上传"]),
    ("/records", []),
]

def main() -> int:
    errors = []
    with sync_playwright() as p:
        browser = p.chromium.launch(headless=True)
        # 默认部署使用自签证书（公测/内网），忽略 TLS 校验以便走查 HTTPS 入口
        page = browser.new_page(ignore_https_errors=True)
        page.on("console", lambda m: errors.append(m.text) if m.type == "error" else None)
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.goto(BASE + "/login", wait_until="networkidle")
        page.locator('input[placeholder*="字母"]').fill(USER)
        page.locator('input[type="password"]').fill(PASSWORD)
        page.locator('button[type="submit"]').click()
        page.wait_for_url(lambda u: "/login" not in u, timeout=15000)
        page.wait_for_load_state("networkidle")
        failed = 0
        for path, needles in PAGES:
            page.goto(BASE + path, wait_until="networkidle")
            page.wait_for_timeout(800)
            text = page.inner_text("body")
            missing = [n for n in needles if n not in text]
            print(f"[e2e] {path}: {'OK' if not missing else 'MISSING ' + str(missing)}")
            if missing:
                failed += 1
        page.goto(BASE + "/", wait_until="networkidle")
        page.wait_for_timeout(800)
        links = page.locator('a[href^="/tasks/"]').count()
        print(f"[e2e] 首页实验链接数：{links}")
        browser.close()
    if errors:
        print(f"[e2e] 控制台错误 {len(errors)} 条：{errors[:5]}", file=sys.stderr)
        failed += 1
    print(f"[e2e] 结果：{'PASS' if failed == 0 else 'FAIL'}")
    return 1 if failed else 0

if __name__ == "__main__":
    sys.exit(main())
