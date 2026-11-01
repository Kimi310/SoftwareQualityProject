// vite.config.ts
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,        // matches the CORS origin in your API
    strictPort: true,  // fail loudly instead of moving to 5174
    host: true,
  },
})
