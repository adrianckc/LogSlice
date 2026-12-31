# LogSlice：從大 log 擷取可覆核嘅片段

**v0.1.0 Preview** · [English](README.md)

你搵到一行錯誤，但對方收到截圖後，未必知佢出自邊一份檔案、前後有冇漏行。LogSlice 可以喺本機搜尋大型 UTF‑8 log，畀你揀一段、預覽，再輸出一份 JSON 收據。對方有同一份原檔，就算改咗檔名，都可以核對整份檔案及所選範圍。預設唔會放入檔名、路徑、搜尋字眼或原文。

**Windows 三步試：**

1. 解壓 Windows x64 ZIP，保留 `LogSliceDesk.exe` 同 `logslice.exe` 喺同一個資料夾。開前者，揀 `examples/demo.log`，搜尋 `WARN`。Windows 介面現為英文。
2. 雙擊結果揀一行，或者設定起訖行，按 **Preview range** 覆核，再按 **Save receipt…**。預設只輸出雜湊及位置；剔選 **Include exact text** 先會包含所選原文。舊檔唔會被覆蓋。
3. 揀同一原檔或相同副本，按 **Verify receipt…** 選收據。只要原檔有一個 byte 改咗，即使唔喺所選範圍，完整驗證都會失敗。掃描期間可按 **Cancel**。

**有咩限制？**

- 大細楷有別嘅純文字搜尋，唔支援 regex、實時追蹤、壓縮檔或跨來源時間線。只係搵字，ripgrep 已經好實用；LogSlice 重點係交接時可以覆核原始位址。
- 行號由 1 開始；byte 位置由 0 開始，左含右不含，計埋原有換行。每行最多 1 MiB；一次選最多 128 行、256 KiB。只支援 UTF‑8（可有 BOM），唔會默默取代讀唔到嘅字元。每行最多預覽 240 個 Unicode 字元，俾截短嘅行唔准連原文匯出，只准出雜湊收據。
- Windows 讀取期間唔接受其他 writer；開緊、仲有程式寫入嘅 log 可能開唔到。請用穩定而獲授權嘅本機副本。搜尋預設最多 20 個命中，唔等於掃晒成個檔；結果會交代有冇讀到 EOF。
- 冇自動上載、冇索引，亦唔會幫你遮敏感資料。即使冇內容，hash、長度同位置仍然可能透露資料。檔案同步、檔案對話框同終端機紀錄由作業系統控制。要分享原文之前先自己睇清楚；雙方都可以改原檔同收據時，收據唔可以證明作者、時間或法律上嘅證物鏈。
- 呢個 Preview 未簽署，唔建議為咗運行而關閉 Windows 安全防護。Windows 桌面版需要 .NET Framework 4.x，CLI 亦可喺 Linux 編譯。

[英文 CLI 指令](README.md#command-line) · [測試方法及 1 GiB 實測](docs/VALIDATION.md) · [同 klogg／ripgrep 比較](docs/RESEARCH.md)

程式授權：**MIT OR Apache-2.0**。
