import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// API origin for the dev/preview proxy. The API listens on http://localhost:5188
// (see src/HighPerformanceGrid.Api/Properties/launchSettings.json, "http" profile).
const apiTarget = process.env.HPG_API_URL ?? 'http://localhost:5188';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: { '/api': { target: apiTarget, changeOrigin: true } },
  },
  preview: {
    port: 4173,
    proxy: { '/api': { target: apiTarget, changeOrigin: true } },
  },
});