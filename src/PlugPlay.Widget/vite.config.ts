import { defineConfig } from 'vite';

// One classic script, no module graph for the host page to care about, and no runtime
// dependencies. A customer pastes a single tag; anything that needed a second request
// would be a second thing that can fail on someone else's website.
export default defineConfig({
  build: {
    target: 'es2022',
    lib: {
      entry: 'src/main.ts',
      name: 'PlugPlayWidget',
      formats: ['iife'],
      fileName: () => 'w.js',
    },
    // Styles are imported as a string and injected into the shadow root, so there must be
    // no separate stylesheet: a widget that needs a second file to look right is a widget
    // that renders unstyled for a moment on a slow connection.
    cssCodeSplit: false,
    // Vite 8 minifies with oxc. Naming esbuild explicitly would require installing it
    // separately, which is a dependency for nothing.
    minify: true,
    reportCompressedSize: true,
    emptyOutDir: true,
  },
  server: {
    port: 5173,
  },
});
