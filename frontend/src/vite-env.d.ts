// src/vite-env.d.ts
/// <reference types="vite/client" />

//use for env's

interface ImportMetaEnv {
  readonly VITE_API_URL: string
}
interface ImportMeta {
  readonly env: ImportMetaEnv
}
