// Gera o main.mjs: npm ci && npm run build
import { build } from 'esbuild';
import { fileURLToPath } from 'node:url';
import { screenSecretPatch } from './screen-secret-patch.mjs';

const stub = fileURLToPath(new URL('./dial-stub.mjs', import.meta.url));

await build({
  entryPoints: ['main.src.mjs'],
  outfile: 'main.mjs',
  bundle: true,
  platform: 'node',
  format: 'esm',
  target: 'node24',
  minify: true,
  legalComments: 'none',
  banner: { js: "import{createRequire as __cr}from'module';const require=__cr(import.meta.url);" },
  plugins: [{
    name: 'audial-no-dial',
    setup(b) {
      b.onResolve({ filter: /[\\/]dial[\\/]DialServer\.js$/ }, (args) =>
        args.importer.includes('yt-cast-receiver') ? { path: stub } : undefined);
    }
  }, screenSecretPatch]
});
