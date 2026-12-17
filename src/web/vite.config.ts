import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// In development the Api runs on its own port (dotnet run --project src/Api). Proxying /api keeps it same-origin,
// as nginx does under docker-compose, so the Api needs no CORS rules.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': {
        target: process.env.API_URL ?? 'http://localhost:5080',
        rewrite: (path) => path.replace(/^\/api/, ''),
      },
    },
  },
  test: {
    environment: 'node',
  },
});
