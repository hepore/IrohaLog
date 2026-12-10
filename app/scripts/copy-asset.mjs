import { copyFileSync, existsSync, mkdirSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, "..");
const src = resolve(root, "..", "assets", "concept", "iroha-tea-v1.png");
const dstDir = resolve(root, "public");
const dst = resolve(dstDir, "iroha-tea-v1.png");

if (!existsSync(src)) {
  console.error("[copy-asset] 找不到立绘:", src);
  process.exit(1);
}

mkdirSync(dstDir, { recursive: true });
copyFileSync(src, dst);
console.log("[copy-asset] 已拷贝立绘到 public/");
