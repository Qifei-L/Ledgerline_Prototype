import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Dev: the prototype API runs on :5199 (dotnet run --urls http://localhost:5199); `npm run build` writes dist/,
// which the C# server serves at / (Program.cs).
export default defineConfig({
  plugins: [react()],
  server: { port: 5173, proxy: { "/api": "http://localhost:5199" } },
});
