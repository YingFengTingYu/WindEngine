import { dotnet } from './_framework/dotnet.js';

const output = [];
const append = message => output.push(String(message));
await dotnet.withModuleConfig({ print: append, printErr: append }).create();
const exitCode = await dotnet.run();
if (exitCode !== 0) throw new Error(['Font tests exited with code ' + exitCode, ...output].join('\n'));
