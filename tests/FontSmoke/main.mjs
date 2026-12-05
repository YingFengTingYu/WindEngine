import { dotnet } from './_framework/dotnet.js';

await dotnet.create();
const exitCode = await dotnet.run();
if (exitCode !== 0) throw new Error('Font tests exited with code ' + exitCode);
