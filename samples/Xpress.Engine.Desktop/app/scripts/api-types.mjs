// Genera src/api.gen.ts con los tipos de la API a partir del contrato del servidor
// (openapi.json del servidor, que ContractTests mantiene igual al que sirve /v1/openapi.json).
// Sin dependencias: openapi-typescript necesita la API de compilador de TypeScript 5 y esta app usa la 7.
//
//   node scripts/api-types.mjs          escribe src/api.gen.ts
//   node scripts/api-types.mjs --check  falla si src/api.gen.ts no está al día con el contrato
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const here = (p) => fileURLToPath(new URL(p, import.meta.url));
const contractPath = here('../../../../src/Xpress.Engine.Server.Next/openapi.json');
const outPath = here('../src/api.gen.ts');

const contract = JSON.parse(readFileSync(contractPath, 'utf8'));
const schemas = contract.components?.schemas ?? {};

const refName = (ref) => ref.replace('#/components/schemas/', '');
const literal = (v) => (v === null ? 'null' : typeof v === 'string' ? `'${v.replaceAll('\\', '\\\\').replaceAll("'", "\\'")}'` : String(v));
// null siempre al final: «string | null».
const union = (parts) => {
  const unique = [...new Set(parts)];
  return [...unique.filter(p => p !== 'null'), ...unique.filter(p => p === 'null')].join(' | ') || 'unknown';
};
const doc = (text, indent) => {
  if (!text) return '';
  const lines = text.trim().split(/\r?\n/);
  if (lines.length === 1) return `${indent}/** ${lines[0].replaceAll('*/', '*\\/')} */\n`;
  return `${indent}/**\n${lines.map(l => `${indent} * ${l.replaceAll('*/', '*\\/')}`.trimEnd()).join('\n')}\n${indent} */\n`;
};

function type(schema, indent) {
  if (!schema || Object.keys(schema).length === 0) return 'unknown';
  if (schema.$ref) return refName(schema.$ref);
  if (schema.oneOf) return union(schema.oneOf.map(s => type(s, indent)));
  if (schema.anyOf) return union(schema.anyOf.map(s => type(s, indent)));
  if (schema.enum) return union(schema.enum.map(literal));
  const types = Array.isArray(schema.type) ? schema.type : schema.type ? [schema.type] : [];
  if (types.length === 0 && schema.properties) types.push('object');
  return union(types.map(t => {
    switch (t) {
      case 'null': return 'null';
      case 'string': return 'string';
      case 'integer': case 'number': return 'number';
      case 'boolean': return 'boolean';
      case 'array': {
        const item = type(schema.items, indent);
        return /[ |]/.test(item) ? `(${item})[]` : `${item}[]`;
      }
      case 'object': return objectType(schema, indent);
      default: return 'unknown';
    }
  }));
}

function objectType(schema, indent) {
  if (!schema.properties) {
    return schema.additionalProperties ? `Record<string, ${type(schema.additionalProperties, indent)}>` : 'Record<string, unknown>';
  }
  const required = new Set(schema.required ?? []);
  const inner = indent + '  ';
  const props = Object.entries(schema.properties).map(([name, prop]) =>
    `${doc(prop.description, inner)}${inner}${/^[A-Za-z_$][\w$]*$/.test(name) ? name : JSON.stringify(name)}${required.has(name) ? '' : '?'}: ${type(prop, inner)};`);
  return `{\n${props.join('\n')}\n${indent}}`;
}

let out = `// GENERADO por scripts/api-types.mjs desde el openapi.json del servidor: no se edita a mano.
// Para cambiarlo se cambia el servidor (Xpress.Engine.Server.Next), se pasa ContractTests y se ejecuta
// «npm run api:types».
`;
for (const [name, schema] of Object.entries(schemas).sort(([a], [b]) => a.localeCompare(b))) {
  out += '\n' + doc(schema.description, '');
  const isObject = schema.properties || schema.type === 'object';
  out += isObject && schema.properties
    ? `export interface ${name} ${objectType(schema, '')}\n`
    : `export type ${name} = ${type(schema, '')};\n`;
}

if (process.argv.includes('--check')) {
  // En Windows git puede dejar el fichero con CRLF: se compara el contenido, no los finales de línea.
  const current = existsSync(outPath) ? readFileSync(outPath, 'utf8').replaceAll('\r\n', '\n') : '';
  if (current !== out) {
    console.error('src/api.gen.ts no está al día con el openapi.json del servidor: ejecuta «npm run api:types».');
    process.exit(1);
  }
} else {
  writeFileSync(outPath, out);
}
