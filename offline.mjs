import { readFileSync, writeFileSync } from 'node:fs';

const html = readFileSync('dist/index.html', 'utf8');
const tag = html.match(/<script[^>]*src="\.\/(assets\/[^"]+\.js)"[^>]*><\/script>/);
if (!tag) throw new Error('No bundled entry in dist/index.html');
const js = readFileSync('dist/' + tag[1], 'utf8').replace(/<\/script/gi, '<\\/script');
const license = readFileSync('LICENSE', 'utf8') + '\n' + readFileSync('node_modules/phaser/LICENSE.md', 'utf8') + '\n' +
  readFileSync('node_modules/three/LICENSE', 'utf8') + '\n' + readFileSync('node_modules/kdbush/LICENSE','utf8');
const page = html.replace(tag[0], () => '<script type="module">' + js + '</script>');
writeFileSync('dist/三国行纪.html', page + '\n<!--\n' + license + '\n-->\n');
