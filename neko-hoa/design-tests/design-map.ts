import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { REPO } from './checks';

export interface Screen { title: string; routes: string[]; roles: string[]; flow: string; artboard: string; states: string[] }
export interface Chunk { id: string; issue: number; screens?: Screen[]; noScreens?: string }

export const map = JSON.parse(readFileSync(join(REPO, 'specs/037-mvp-design-foundation/design/design-map.json'), 'utf8')) as { flows: string; chunks: Chunk[] };
export const allScreens = map.chunks.flatMap(c => c.screens ?? []);
