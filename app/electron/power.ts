// Shut down or suspend the computer when a long job ends. Free of Electron imports so the unit tests can load it.
import { spawn } from 'node:child_process';
import { appendFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';

export type PowerAction = 'shutdown' | 'suspend';

export interface PowerCommand {
  cmd: string;
  args: string[];
}

/**
 * The command that does it on each OS, without asking for a password:
 * Linux asks logind (`systemctl`, allowed for the user at the desk), Windows uses `shutdown` and `SetSuspendState`
 * (when hibernation is switched on in Windows, that call hibernates instead of sleeping: the machine still stops and wakes with the work intact),
 * macOS asks System Events and `pmset`.
 */
export function powerCommand(platform: NodeJS.Platform, action: PowerAction): PowerCommand {
  if (platform === 'win32') {
    return action === 'shutdown' ? { cmd: 'shutdown', args: ['/s', '/t', '0'] } : { cmd: 'rundll32.exe', args: ['powrprof.dll,SetSuspendState', '0,1,0'] };
  }
  if (platform === 'darwin') {
    return action === 'shutdown' ? { cmd: 'osascript', args: ['-e', 'tell app "System Events" to shut down'] } : { cmd: 'pmset', args: ['sleepnow'] };
  }
  return action === 'shutdown' ? { cmd: 'systemctl', args: ['poweroff'] } : { cmd: 'systemctl', args: ['suspend'] };
}

/** Runs a command and resolves when it exits cleanly. Injected so a test never runs the real thing. */
export type CommandRunner = (command: PowerCommand) => Promise<void>;

export function runPowerCommand(command: PowerCommand): Promise<void> {
  return new Promise((resolve, reject) => {
    const child = spawn(command.cmd, command.args, { stdio: 'ignore', windowsHide: true });
    child.once('error', reject);
    child.once('exit', (code) => (code === 0 ? resolve() : reject(new Error(`${command.cmd} exited with ${String(code)}`))));
  });
}

export interface PowerOptions {
  platform: NodeJS.Platform;
  runner: CommandRunner;
  /** MUNINN_FAKE_POWER=1: the request is written to this file and nothing is run. */
  fakeFile?: string | null;
}

export function isPowerAction(value: unknown): value is PowerAction {
  return value === 'shutdown' || value === 'suspend';
}

/** Asks the OS to shut down or suspend; with `fakeFile` it only records `poweroff` / `suspend` there. */
export async function requestPower(action: PowerAction, options: PowerOptions): Promise<void> {
  const command = powerCommand(options.platform, action);
  if (options.fakeFile) {
    mkdirSync(path.dirname(options.fakeFile), { recursive: true });
    appendFileSync(options.fakeFile, `${JSON.stringify({ request: action === 'shutdown' ? 'poweroff' : 'suspend', command: [command.cmd, ...command.args].join(' '), at: new Date().toISOString() })}\n`);
    return;
  }
  await options.runner(command);
}
