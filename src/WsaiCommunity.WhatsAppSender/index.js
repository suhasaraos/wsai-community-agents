#!/usr/bin/env node
'use strict';

const { Client, NoAuth } = require('whatsapp-web.js');
const qrcode = require('qrcode-terminal');
const fs = require('fs');
const path = require('path');

// ── Config ────────────────────────────────────────────────────────────────────
const config = JSON.parse(
  fs.readFileSync(path.join(__dirname, 'config.json'), 'utf8')
);

const listGroupsMode = process.argv.includes('--list-groups');
const today = new Date().toISOString().slice(0, 10); // YYYY-MM-DD
const outputDir = path.resolve(__dirname, config.outputDir);

// ── Helpers ───────────────────────────────────────────────────────────────────

/** Read a channel's .txt file for today, or return null if not found. */
function readChannelFile(channel) {
  const filename = `news-${config.provider}-${today}-${channel}.txt`;
  const filepath = path.join(outputDir, filename);
  if (!fs.existsSync(filepath)) return null;
  return fs.readFileSync(filepath, 'utf8').trim();
}

/** Find a WhatsApp group whose name contains partialName (case-insensitive). */
function findGroup(chats, partialName) {
  return chats.find(
    c => c.isGroup && c.name.toLowerCase().includes(partialName.toLowerCase())
  );
}

// ── Client ────────────────────────────────────────────────────────────────────
// Resolve Chrome executable — prefer puppeteer's own API, fall back to cache scan.
let chromeExe;
try {
  const puppeteer = require('puppeteer');
  chromeExe = puppeteer.executablePath();
} catch {
  // Fall back: scan ~/.cache/puppeteer/chrome for any win64 build
  const PUPPETEER_CACHE = path.join(
    process.env.USERPROFILE || process.env.HOME || '',
    '.cache', 'puppeteer', 'chrome'
  );
  if (fs.existsSync(PUPPETEER_CACHE)) {
    const versions = fs.readdirSync(PUPPETEER_CACHE).filter(d => d.startsWith('win64-'));
    if (versions.length) {
      versions.sort((a, b) => b.localeCompare(a, undefined, { numeric: true }));
      const candidate = path.join(PUPPETEER_CACHE, versions[0], 'chrome-win64', 'chrome.exe');
      if (fs.existsSync(candidate)) chromeExe = candidate;
    }
  }
}
if (!chromeExe) {
  console.error('Chrome not found. Run:  npx puppeteer browsers install chrome');
  process.exit(1);
}
console.log(`Using Chrome: ${chromeExe}\n`);

const client = new Client({
  authStrategy: new NoAuth(),
  puppeteer: {
    headless: true,
    executablePath: chromeExe,
    args: ['--no-sandbox', '--disable-setuid-sandbox'],
  },
});

client.on('qr', qr => {
  console.log(
    '\nScan this QR code with WhatsApp  →  Settings › Linked Devices › Link a Device\n'
  );
  qrcode.generate(qr, { small: true });
});

client.on('loading_screen', (percent, message) => {
  process.stdout.write(`\rLoading ${percent}%  ${message}          `);
});

client.on('authenticated', () => {
  process.stdout.write('\n');
  console.log('✓ Authenticated');
});

client.on('ready', async () => {
  console.log('✓ WhatsApp ready\n');

  const chats = await client.getChats();
  const groups = chats.filter(c => c.isGroup);

  // ── --list-groups mode ─────────────────────────────────────────────────────
  if (listGroupsMode) {
    console.log(`Found ${groups.length} group(s):\n`);
    groups
      .slice()
      .sort((a, b) => a.name.localeCompare(b.name))
      .forEach(g => console.log(`  • ${g.name}`));
    console.log(
      '\nUpdate config.json › "channels" with the exact (or partial) group names shown above.'
    );
    await client.destroy();
    return;
  }

  // ── Send mode ──────────────────────────────────────────────────────────────
  const results = [];

  for (const [channel, groupName] of Object.entries(config.channels)) {
    const text = readChannelFile(channel);

    if (!text) {
      results.push({ channel, status: 'SKIP', detail: `no file for today (news-${config.provider}-${today}-${channel}.txt)` });
      continue;
    }

    const group = findGroup(groups, groupName);
    if (!group) {
      results.push({ channel, status: 'SKIP', detail: `no group matching "${groupName}" — run --list-groups to find the right name` });
      continue;
    }

    try {
      await group.sendMessage(text);
      results.push({ channel, status: 'SENT', detail: `→ "${group.name}"` });
    } catch (err) {
      results.push({ channel, status: 'ERROR', detail: err.message });
    }
  }

  // ── Summary ────────────────────────────────────────────────────────────────
  console.log('── Results ─────────────────────────────────────────');
  for (const r of results) {
    const icon = r.status === 'SENT' ? '✓' : r.status === 'SKIP' ? '⊘' : '✗';
    console.log(`  ${icon} [${r.channel.padEnd(20)}] ${r.status}  ${r.detail}`);
  }
  console.log('────────────────────────────────────────────────────\n');

  await client.destroy();
});

client.on('auth_failure', msg => {
  console.error('\n✗ Authentication failed:', msg);
  process.exit(1);
});

client.on('disconnected', reason => {
  console.log('Disconnected:', reason);
});

// ── Start ─────────────────────────────────────────────────────────────────────
console.log(`WSAI WhatsApp Sender  |  ${today}  |  provider: ${config.provider}`);
console.log(`Output dir : ${outputDir}`);
console.log(`Mode       : ${listGroupsMode ? 'list groups' : `send ${Object.keys(config.channels).length} channels`}\n`);

client.initialize();
