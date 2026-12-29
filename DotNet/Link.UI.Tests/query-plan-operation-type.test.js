const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const view = fs.readFileSync(
    path.join(__dirname, '../Link.UI/Views/QueryPlans/Index.cshtml'),
    'utf8'
);

function extractFunction(name) {
    const pattern = new RegExp(
        '^    function ' + name + '\\([^\\n]*\\) \\{[\\s\\S]*?^    \\}',
        'm'
    );

    const match = view.match(pattern);
    assert.ok(match, `Expected to find ${name}`);
    return match[0];
}

const context = vm.createContext({});

vm.runInContext([
    extractFunction('normalizeOperationType'),
    extractFunction('readQueriesFromContainer')
].join('\n'), context);

function renderOperationOptions(value) {
    const builder = extractFunction('buildQueryCard');
    const start = builder.indexOf(
        'var operationType = normalizeOperationType(q.operationType);'
    );
    const end = builder.indexOf('body.appendChild(refArea);', start);

    assert.ok(start >= 0 && end > start);

    context.q = { operationType: value, paged: 100 };
    context.refArea = {};
    context.esc = value => String(value)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;');

    vm.runInContext(builder.slice(start, end), context);

    return Array.from(
        context.refArea.innerHTML.matchAll(
            /<option value="([^"]*)"([^>]*)>([^<]*)<\/option>/g
        ),
        match => ({
            value: match[1],
            selected: /\bselected\b/.test(match[2]),
            label: match[3]
        })
    );
}

function collectOperationType(value, configType = 'Reference') {
    const fields = {
        '.qe-configtype': { value: configType },
        '.qe-resource': { value: 'Location' },
        '.qe-optype': { value },
        '.qe-paged': { value: '100' }
    };

    const card = {
        querySelector: selector => fields[selector],
        querySelectorAll: () => []
    };

    context.document = {
        getElementById: () => ({
            querySelectorAll: () => [card]
        })
    };

    return context.readQueriesFromContainer('initialQueryRows')[0];
}

const supportedOperations = [
    { value: 0, name: 'Read' },
    { value: 1, name: 'Search' },
    { value: 2, name: 'SearchPost' }
];

for (const { value, name } of supportedOperations) {
    test(`normalizes ${name} numeric and named values`, () => {
        const expected = String(value);

        for (const input of [
            value,
            expected,
            name,
            `  ${name.toUpperCase()}  `
        ]) {
            assert.equal(
                context.normalizeOperationType(input),
                expected
            );
        }
    });

    test(`renders and collects ${name} as ${value}`, () => {
        const options = renderOperationOptions(value);
        const selected = options.filter(option => option.selected);

        assert.equal(options.length, 4);
        assert.equal(selected.length, 1);
        assert.equal(selected[0].label, name);
        assert.equal(selected[0].value, String(value));

        const entry = collectOperationType(selected[0].value);

        assert.equal(entry.operationType, value);
        assert.equal(entry.paged, 100);
    });
}

test('missing values retain an empty selection', () => {
    for (const input of [null, undefined, '', '   ']) {
        assert.equal(context.normalizeOperationType(input), '');

        const options = renderOperationOptions(input);
        const selected = options.filter(option => option.selected);

        assert.equal(selected.length, 1);
        assert.equal(selected[0].value, '');
        assert.equal(
            collectOperationType(selected[0].value).operationType,
            null
        );
    }
});

test('unsupported stored integers are preserved', () => {
    for (const value of [3, 99, -1, 2147483647, -2147483648]) {
        assert.equal(
            context.normalizeOperationType(value),
            String(value)
        );

        const options = renderOperationOptions(value);
        const selected = options.filter(option => option.selected);

        assert.equal(options.length, 5);
        assert.equal(selected.length, 1);
        assert.equal(selected[0].value, String(value));
        assert.equal(
            selected[0].label,
            `Unsupported operation (${value})`
        );

        const entry = collectOperationType(selected[0].value);

        assert.equal(entry.operationType, value);
        assert.equal(entry.paged, 100);
    }
});

test('unsupported integer strings are preserved', () => {
    assert.equal(context.normalizeOperationType(' 99 '), '99');
    assert.equal(context.normalizeOperationType('-1'), '-1');
});

test('invalid non-integer values are not treated as stored integers', () => {
    for (const value of [
        'Unknown',
        '3abc',
        1.5,
        NaN,
        Infinity,
        2147483648,
        -2147483649
    ]) {
        assert.equal(context.normalizeOperationType(value), '');
    }
});

test('unsupported operation can be replaced by a supported operation', () => {
    const options = renderOperationOptions(3);

    for (const { value } of supportedOperations) {
        const option = options.find(
            option => option.value === String(value)
        );

        assert.ok(option);
        assert.equal(
            collectOperationType(option.value).operationType,
            value
        );
    }
});

test('operation can be explicitly cleared', () => {
    const options = renderOperationOptions(3);
    const emptyOption = options.find(option => option.value === '');

    assert.ok(emptyOption);
    assert.equal(
        collectOperationType(emptyOption.value).operationType,
        null
    );
});

test('Parameter queries do not serialize Reference options', () => {
    const entry = collectOperationType('3', 'Parameter');

    assert.equal(entry.operationType, null);
    assert.equal(entry.paged, null);
    assert.equal(entry.parameters.length, 0);
});