import {readFileSync, readdirSync, statSync} from 'node:fs';
import path from 'node:path';
import {describe, expect, it} from 'vitest';

const coreDir = path.resolve(__dirname);

function filesMatching(dir: string, include: RegExp, exclude?: RegExp): string[] {
  return readdirSync(dir).flatMap(entry => {
    const full = path.join(dir, entry);
    if (statSync(full).isDirectory()) {
      return filesMatching(full, include, exclude);
    }
    return include.test(full) && !exclude?.test(full) ? [full] : [];
  });
}

const stylesheets = filesMatching(coreDir, /\.css$/)
  .map(file => readFileSync(file, 'utf8'))
  .join('\n');

const usedClasses = new Set<string>();
for (const file of filesMatching(coreDir, /\.tsx$/, /\.test\.tsx$/)) {
  const contents = readFileSync(file, 'utf8');
  for (const match of contents.matchAll(/nhsn-link__[a-z0-9-]+/g)) {
    usedClasses.add(match[0]);
  }
}

describe('component stylesheet', () => {
  it('finds classes to check', () => {
    expect(usedClasses.size).toBeGreaterThan(10);
  });

  it.each([...usedClasses].sort())('a stylesheet defines .%s', className => {
    expect(stylesheets).toContain(`.${className}`);
  });
});
