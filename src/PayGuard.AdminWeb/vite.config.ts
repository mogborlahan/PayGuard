import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// PayGuard Admin — React/TS rewrite (A-series).
//
// The app is built with base '/admin/' so it can be served by the AdminApi
// behind the same URL the vanilla SPA uses (see AdminApi Program.cs and the
// Admin:ReactUi flag). `vite build` emits straight into the AdminApi wwwroot
// (admin-react/) so the existing publish/copy pipeline picks it up.
//
// Dev mode proxies the AdminApi (REST + /hubs/admin) and the Web host
// (/hubs/dispute-chat live chat) so the SPA can be developed standalone.
export default defineConfig({
  plugins: [react()],
  base: '/admin/',
  server: {
    port: 5173,
    proxy: {
      // AdminApi REST (auth, disputes, rulings, ops, ...)
      '/api': { target: 'http://localhost:5002', changeOrigin: true },
      // AdminApi SignalR hub (/hubs/admin)
      '/hubs/admin': { target: 'http://localhost:5002', changeOrigin: true, ws: true },
      // Dispute live-chat hub is hosted by the Web app
      '/hubs/dispute-chat': { target: 'http://localhost:5001', changeOrigin: true, ws: true },
    },
  },
  build: {
    outDir: '../PayGuard.AdminApi/wwwroot/admin-react',
    emptyOutDir: true,
  },
});
