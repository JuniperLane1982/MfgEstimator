import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The dev server proxies /api to the C# API so the browser needs no CORS setup.
export default defineConfig({
  plugins: [react()],
  server: { proxy: { '/api': 'http://localhost:5281' } },
})
