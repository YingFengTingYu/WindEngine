import assert from 'node:assert/strict';
import test from 'node:test';
import { bindReplay } from '../BrowserConformance/invoke.mjs';

const name = 'ManagedNet10.Smoke.Program::TestReflection';
const config = {selector: name, suite: 'Smoke', profile: 'upstream-contracts', adapterSha256: 'A', guestSha256: 'G'};
const inputs = [new Uint8Array([1]), new Uint8Array([2]), new Uint8Array([3])];
test('archived format calls the three-image default export', () => {
    let count = 0;
    const runner = bindReplay({runConformance(...actual) { assert.deepEqual(actual, inputs); count++; }}, [[name, 'AQ==']]);
    runner.invoke(name, 'AQ==', ...inputs);
    assert.equal(count, 1);
    assert.equal(runner.playerVersion, undefined);
});
test('configured transport preserves byte inputs, full selector, profile and expected hashes', () => {
    let count = 0;
    const runner = bindReplay({getExternalCoreClrPlayerVersion: () => 'test-js',
        runExternalCoreClrContract(...actual) {
            assert.deepEqual(actual, [...inputs, 'Smoke', name, 'upstream-contracts', 'A', 'G']);
            count++;
            return 'passed';
        }}, [[name, config]]);
    runner.invoke(name, config, ...inputs);
    assert.equal(count, 1);
    assert.equal(runner.playerVersion, 'test-js');
});
test('configured transport checks export availability, the job selector and the managed return', () => {
    assert.throws(() => bindReplay({runConformance() {}}, [[name, config]]), /opt-in/);
    assert.throws(() => bindReplay({}, [['other', config]]), /batch/);
    const runner = bindReplay({getExternalCoreClrPlayerVersion: () => 'test-js',
        runExternalCoreClrContract: () => undefined}, [[name, config]]);
    assert.throws(() => runner.invoke(name, config, ...inputs), /Unexpected contract return/);
});
test('trusted default recognizes only its host-validated rejection, preserving the actual message', () => {
    const value = {...config, profile: 'default', setting: 'layout-metadata'};
    const mock = result => bindReplay({getExternalCoreClrPlayerVersion: () => 'test-js',
        runExternalCoreClrContract: () => result}, [[name, value]]);
    assert.deepEqual(mock('expected-default:layout-metadata\nSystem.InvalidOperationException: missing metadata')
        .invoke(name, value, ...inputs), {status: 'expected-default', diagnostic: 'System.InvalidOperationException: missing metadata'});
    assert.throws(() => mock('expected-default:explicit-gc\nunrelated').invoke(name, value, ...inputs));
    assert.throws(() => mock('expected-default:layout-metadata\n').invoke(name, value, ...inputs));
});
