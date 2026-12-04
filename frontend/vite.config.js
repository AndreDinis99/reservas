import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    // Os pedidos a /api vão para o backend ASP.NET Core. Assim o frontend e a API
    // ficam na mesma origem e o cookie de sessão funciona sem CORS.
    proxy: {
      '/api': 'http://localhost:5253',
    },
  },
})
