"""
展示腳本：以「今天 = 2026-10-14」跑一次完整流程，產出所有交付物（不寄信）。

1. 清空並重新匯入（設定檔、舊追蹤表、三家素材）
2. 線索案件：負責業務確認需求單 → 進入提案 → 產生報價草稿
3. 模擬主管／總經理在系統按核准（正式使用時由本人登入按）
4. 產生報價單 docx、放進寄件匣
5. 三家各產生一份週報（10/8–10/14），放進寄件匣
6. 把寄件匣內容與週報匯出到 output/，方便檢查

寄信要另外在畫面上按「寄出」（需要 SMTP 設定與測試信箱）。
"""
import json
import os
import re

import api
from api import call

ROOT = os.path.join(os.path.dirname(__file__), "..")
OUT = os.path.join(ROOT, "output")


def main():
    s = call("POST", "/api/admin/reset-import")
    api._tokens.clear()  # 重新匯入後帳號重建，要重新登入
    print(f"匯入：{s['companies']} 家試用客戶、舊案 {s['legacyCases']} 件、素材 {s['materials']} 份（略過 {s['ignoredMaterials']} 份）")
    print(f"新案 {s['newCases']} 件：線索 {s['leads']}、待補資料 {s['incomplete']}；追問信草稿 {s['followUpDrafts']} 封")
    for line in s["log"]:
        print("  -", line)

    users = call("GET", "/api/auth/demo-users")
    staff = {u["email"]: u for u in users}

    def person(company, title):
        return next(u["email"] for u in users if u["companyCode"] == company and u["title"] == title)

    rows = []
    for c in call("GET", "/api/cases"):
        if c["isLegacy"] or c["status"] != "線索":
            continue
        detail = call("GET", f"/api/cases/{c['id']}")
        owner = next(u["email"] for u in users if u["displayName"].startswith(c["owner"] + "（"))
        call("POST", f"/api/cases/{c['id']}/confirm", as_user=owner)
        call("POST", f"/api/cases/{c['id']}/advance", as_user=owner)
        q = call("POST", f"/api/quotes/case/{c['id']}", as_user=owner)
        for level in q["requiredApprovals"]:
            q = call("POST", f"/api/quotes/{q['id']}/approve", {"level": level}, as_user=person(c["companyCode"], level))
        mail = call("POST", f"/api/quotes/{q['id']}/prepare-send", as_user=owner)
        rows.append((c, q, mail))
        print(f"{c['caseNo']} {c['clientCompany']}：報價 {q['quoteNo']} 未稅 {q['price']:,}／含稅 {q['taxIncluded']:,}／"
              f"毛利 {q['margin']:.1%}／{q['budgetHint']}／核准：{'、'.join(q['requiredApprovals'])}")

    for code in ["LY", "NX", "MQ"]:
        call("POST", f"/api/reports/weekly/{code}/queue")
        rep = call("GET", f"/api/reports/weekly/{code}")
        os.makedirs(os.path.join(OUT, "週報"), exist_ok=True)
        name = rep["report"]["companyName"]
        with open(os.path.join(OUT, "週報", f"週報_{name}_1008-1014.html"), "w", encoding="utf-8") as f:
            f.write(f"<!doctype html><meta charset=utf-8><title>{name} 週報</title>" + rep["html"])

    os.makedirs(os.path.join(OUT, "寄件匣"), exist_ok=True)
    for m in call("GET", "/api/outbox"):
        fn = re.sub(r"[\\/:*?\"<>|]", "_", f"{m['id']:02d}_{m['kind']}_{m['subject']}")[:120]
        ext = "html" if m["kind"] == "週報" else "txt"
        with open(os.path.join(OUT, "寄件匣", fn + "." + ext), "w", encoding="utf-8") as f:
            if ext == "txt":
                f.write(f"收件人（原）：{m['originalTo']}\n副本（原）：{m['originalCc']}\n主旨：{m['subject']}\n附件：{os.path.basename(m['attachmentPath'] or '') or '無'}\n狀態：{m['status']}\n\n{m['body']}")
            else:
                f.write(f"<!doctype html><meta charset=utf-8><p>收件人（原）：{m['originalTo']}｜主旨：{m['subject']}</p>{m['body']}")
    print("已匯出到 output/（報價單、寄件匣、週報）")


if __name__ == "__main__":
    main()
