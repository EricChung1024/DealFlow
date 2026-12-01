import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// 開發時把 /api 轉給後端。
// 預設 build 進 API 的 wwwroot（同一個網址就能展示）；Vercel 用 vercel.json 的指令改輸出到 dist。
export default defineConfig({
  plugins: [react()],
  server: { proxy: { '/api': 'http://localhost:5076' } },
  build: { outDir: '../src/DealFlow.Api/wwwroot', emptyOutDir: true },
})
