import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const project = fileURLToPath(new URL('../src/dotnet/Apps/MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj', import.meta.url));
const cases = [
  { configuration: 'Debug', enabled: false, expected: 0 },
  { configuration: 'Debug', enabled: true, expected: 2 },
  { configuration: 'Release', enabled: true, expected: 0 },
];

for (const test of cases) {
  const result = spawnSync('dotnet', [
    'msbuild', project, `-p:Configuration=${test.configuration}`,
    `-p:EnableMauiDevFlow=${test.enabled}`, '-p:NativeWindowsOnly=true',
    '-getItem:PackageReference', '-getProperty:DefineConstants',
  ], { encoding: 'utf8' });
  if (result.status !== 0) throw new Error(`MSBuild evaluation failed: ${result.stderr}`);
  const evaluation = JSON.parse(result.stdout);
  const references = evaluation.Items.PackageReference.filter(item => item.Identity.startsWith('Microsoft.Maui.DevFlow.'));
  const defined = evaluation.Properties.DefineConstants.split(';').includes('MAUI_DEVFLOW');
  if (references.length !== test.expected || defined !== (test.expected > 0)) {
    throw new Error(`Unexpected DevFlow gating: ${test.configuration}, opt-in ${test.enabled}`);
  }
  console.log(`Passed: ${test.configuration}, opt-in ${test.enabled}`);
}
