/** Une la raíz de un destino y una ruta de dentro ('' es la raíz), con el separador de esa raíz. */
export function joinPath(root: string, inside: string): string {
  if (!inside) return root;
  const sep = root.includes('\\') ? '\\' : '/';
  return `${root.replace(/[\\/]+$/, '')}${sep}${inside.replace(/[\\/]+/g, sep).replace(/^[\\/]+/, '')}`;
}

/** Lo contrario: la ruta dentro de esa raíz. */
export const relativeTo = (root: string, path: string) => path.slice(root.replace(/[\\/]+$/, '').length).replace(/^[\\/]+|[\\/]+$/g, '');

/** La misma carpeta, acabe o no en separador. */
export const samePath = (a: string, b: string) => a.replace(/[\\/]+$/, '') === b.replace(/[\\/]+$/, '');

export const nameOf = (path: string) => path.split(/[\\/]/).filter(Boolean).pop() ?? path;
