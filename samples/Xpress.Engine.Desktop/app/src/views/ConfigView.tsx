import { useEffect, useState } from 'react';
import { api, formatBytes, type Ahead, type AppSettings, type BlockMemory, type MemoryMode, type MemoryPreset, type MemoryPresets, type MoveRemoval, type RepeatedFiles, type SettingsChange, type Snapshot } from '../api';
import { Confirm } from '../Confirm';
import { Dropdown } from '../Dropdown';
import { Icon, type IconName } from '../icons';
import { customFolderToday, deviceGroups, structureOf, structures, type GroupKey } from '../model';
import { isLinux } from '../platform';
import { savedTheme, setTheme, type Theme } from '../theme';
import { RECENT_COUNTS, SIDEBAR_TEXT_MIN_WIDTH, useRecentCount, useSidebarTexts } from '../sidebarPrefs';

type BoolKey = keyof AppSettings['unbuffered'];

const writeRows: { key: BoolKey; icon: IconName; label: string }[] = [
  { key: 'internal', icon: 'hdd', label: 'Discos internos y de arranque' },
  { key: 'network', icon: 'net', label: 'Discos de red' },
  { key: 'external', icon: 'disk', label: 'Discos externos' },
  { key: 'memories', icon: 'usb', label: 'Memorias y celulares' },
];

/** Pestañas de la configuración: cada una agrupa lo que afecta a lo mismo. */
const tabs = [
  { id: 'general', icon: 'gear', label: 'General', hint: 'Lo que vale para toda la app' },
  { id: 'structure', icon: 'tree', label: 'Estructura', hint: 'Dónde quedan los ficheros' },
  { id: 'write', icon: 'hdd', label: 'Escritura', hint: 'Cómo se escribe en cada tipo de dispositivo' },
  { id: 'ram', icon: 'stack', label: 'Memoria', hint: 'Cuánta RAM usa la copia' },
  { id: 'index', icon: 'search', label: 'Indexado', hint: 'Cuánto recuerda el explorador de cada dispositivo' },
] as const;
type Tab = typeof tabs[number]['id'];

/** Configuración general, agrupada en pestañas. */
export function ConfigView({ settings, restartRequired, onSave, snapshot }: {
  settings?: AppSettings;
  /** Hay algo cambiado que no vale hasta abrir la app otra vez. */
  restartRequired: boolean;
  onSave: (change: SettingsChange) => void;
  snapshot?: Snapshot;
}) {
  const [tab, setTab] = useState<Tab>(() => tabs.find(t => t.id === localStorage.getItem('configTab'))?.id ?? 'general');
  const choose = (t: Tab) => { setTab(t); localStorage.setItem('configTab', t); };

  return (
    <div className="config">
      <div className="tabs" role="tablist" aria-label="Configuración">
        {tabs.map(t => (
          <button key={t.id} role="tab" aria-selected={tab === t.id} data-tip={t.hint} onClick={() => choose(t.id)}>
            <Icon name={t.icon} size={14} />{t.label}
          </button>
        ))}
      </div>
      {!settings
        ? <div className="page wide"><p className="mute">Cargando la configuración…</p></div>
        : tab === 'general' ? <GeneralTab settings={settings} restartRequired={restartRequired} onSave={onSave} />
        : tab === 'structure' ? <StructureTab settings={settings} onSave={onSave} />
        : tab === 'write' ? <WriteTab settings={settings} onSave={onSave} />
        : tab === 'ram' ? <RamTab settings={settings} restartRequired={restartRequired} onSave={onSave} snapshot={snapshot} />
        : <IndexTab settings={settings} onSave={onSave} />}
    </div>
  );
}

function StructureTab({ settings, onSave }: { settings: AppSettings; onSave: (change: SettingsChange) => void }) {
  const [key, setKey] = useState<GroupKey>(() => deviceGroups.find(g => g.key === localStorage.getItem('structureCategory'))?.key ?? 'disks');
  const choose = (k: GroupKey) => { setKey(k); localStorage.setItem('structureCategory', k); };
  const c = deviceGroups.find(x => x.key === key)!;
  const { structure } = settings;
  const mode = structureOf(structure[key]);
  const inside = `${key}Inside` as const;
  return (
    <div className="page wide" role="tabpanel">
      <div className="ramhead">
        <h2>Estructura</h2>
        <div className="segmini" role="group" aria-label="Tipo de dispositivo">
          {deviceGroups.map(x => (
            <button key={x.key} type="button" className={x.key === key ? 'chip on' : 'chip'}
              aria-pressed={x.key === key} onClick={() => choose(x.key)}>{x.label}</button>
          ))}
        </div>
      </div>
      <p className="mute">Dónde quedan los ficheros en {c.label.toLowerCase()}. Cada tipo de dispositivo tiene la suya.</p>
      <div className="devlist">
        <label className="dev">
          <Icon name={c.icon} size={16} />
          <div className="dinfo">
            <span>Al tirar en Destinos</span>
            <small>{mode.hint}</small>
          </div>
          <Dropdown label={`Estructura: ${c.label}`} value={mode.mode} onChange={v => onSave({ structure: { [key]: v } })}
            options={structures.map(s => ({ value: s.mode, label: s.label, icon: s.icon }))} />
        </label>
        <label className="dev">
          <Icon name="search" size={16} />
          <div className="dinfo">
            <span>Al soltar en el explorador, usar esta estructura</span>
            <small>{structure[inside] ? `Sí: «${mode.label}» dentro de la carpeta abierta` : 'No: como un explorador (un fichero queda suelto y una carpeta, con lo suyo)'}</small>
          </div>
          <button className="switch" role="switch" aria-checked={structure[inside]} aria-label={`Usar la estructura en el explorador: ${c.label}`}
            onClick={e => { e.preventDefault(); onSave({ structure: { [inside]: !structure[inside] } }); }} />
        </label>
      </div>
      <h2 className="sp">Carpeta personalizada</h2>
      <p className="mute">La misma para todos los dispositivos que usen «Carpeta personalizada».</p>
      <div className="devlist">
        <label className="dev">
          <Icon name="folderStar" size={16} />
          <div className="dinfo">
            <span>Nombre</span>
            <small>Hoy se usará: {customFolderToday(structure)}</small>
          </div>
          <input autoCorrect="off" autoCapitalize="off" autoComplete="off" spellCheck={false} className="txtin" key={structure.customFolder} defaultValue={structure.customFolder}
            onBlur={e => e.target.value !== structure.customFolder && onSave({ structure: { customFolder: e.target.value } })}
            onKeyDown={e => e.key === 'Enter' && (e.target as HTMLInputElement).blur()} aria-label="Nombre de la carpeta personalizada" />
        </label>
        <label className="dev">
          <Icon name="clock" size={16} />
          <div className="dinfo">
            <span>Añadir la fecha</span>
            <small>Queda como «{structure.customFolder} (dd-mm-aaaa)», con la fecha del día</small>
          </div>
          <button className="switch" role="switch" aria-checked={structure.addDate} aria-label="Añadir la fecha"
            onClick={e => { e.preventDefault(); onSave({ structure: { addDate: !structure.addDate } }); }} />
        </label>
      </div>
      <p className="mute note">«Solo ficheros» en una tirada: el botón del documento en la barra de arriba de Destinos, junto a la búsqueda, o Alt pulsada al soltar.</p>
    </div>
  );
}

function WriteTab({ settings, onSave }: { settings: AppSettings; onSave: (change: SettingsChange) => void }) {
  return (
    <div className="page wide" role="tabpanel">
      <h2>Escritura</h2>
      <p className="mute">Con o sin la caché del sistema, por tipo de dispositivo. <b>Marcado: sin búfer · desmarcado: con búfer.</b> Se aplica a los dispositivos que se conecten después de cambiarlo.</p>
      <div className="devlist">
        {writeRows.map(r => (
          <label className="dev" key={r.key}>
            <Icon name={r.icon} size={16} />
            <div className="dinfo">
              <span>{r.label}</span>
            </div>
            <span className={settings.unbuffered[r.key] ? 'bufstate on' : 'bufstate'}>{settings.unbuffered[r.key] ? 'Sin búfer' : 'Con búfer'}</span>
            <button className="switch" role="switch" aria-checked={settings.unbuffered[r.key]} aria-label={`${r.label}: ${settings.unbuffered[r.key] ? 'sin búfer' : 'con búfer'}`}
              onClick={e => { e.preventDefault(); onSave({ unbuffered: { [r.key]: !settings.unbuffered[r.key] } }); }} />
          </label>
        ))}
      </div>
    </div>
  );
}

type RamKey = 'sharedRam' | 'processRam' | 'extraRam' | 'keepFreeRam';

/** `values`, en bytes. */
type RamRowDef = { key: RamKey; label: string; hint: string; values: number[]; zeroLabel?: string };

const MB = 1024 * 1024;
const GB = 1024 * MB;
const mb256 = Array.from({ length: 16 }, (_, i) => (i + 1) * 256 * MB);

// La RAM de cada dispositivo: lo que de verdad se toca en el día a día.
const deviceRamRows: RamRowDef[] = [
  { key: 'processRam', label: 'RAM por dispositivo', hint: 'Lo que cada dispositivo puede tener leído sin escribir para aceptar otro fichero',
    values: mb256 },
  { key: 'extraRam', label: 'RAM extra por dispositivo', hint: 'Para aceptar ficheros: un dispositivo algo por encima de su RAM se suma a la lectura de los demás en vez de esperar otra',
    values: Array.from({ length: 9 }, (_, i) => i * 128 * MB) },
];

// Lo que protege a todo el proceso por encima de los dispositivos.
const freeRamRow: RamRowDef = {
  key: 'keepFreeRam', label: 'RAM libre que se deja al sistema',
  hint: 'La copia nunca la ocupa: si la RAM libre baja de aquí, la lectura espera',
  values: Array.from({ length: 9 }, (_, i) => i * GB),
};

const memoryModes: { mode: MemoryMode; label: string; hint: string }[] = [
  { mode: 'bounded', label: 'Acotada', hint: 'Cola acotada por dispositivo: si el fichero cabe en la RAM libre (y «Limitar RAM» está apagado) se encola entero y el lector sigue; si no, la cola es la RAM por dispositivo + extra y espera al más lento de ese fichero' },
  { mode: 'throughput', label: 'Con adelantamiento', hint: 'La cola no tiene tope: los dispositivos rápidos se adelantan a los lentos, hasta el techo de toda la copia' },
];

function RamRow({ row, settings, onSave }: {
  row: RamRowDef;
  settings: AppSettings;
  onSave: (change: SettingsChange) => void;
}) {
  return (
    <label className="dev">
      <Icon name="stack" size={16} />
      <div className="dinfo">
        <span>{row.label}</span>
        <small>{row.hint}</small>
      </div>
      <Dropdown label={row.label} value={settings.memory[row.key] ?? 0} onChange={v => onSave({ memory: { [row.key]: row.key === 'sharedRam' && v === 0 ? null : v } })}
        options={row.values.map(v => ({ value: v, label: v === 0 ? (row.zeroLabel ?? 'Nada') : formatBytes(v) }))} />
    </label>
  );
}

const presetLabels: { id: MemoryPreset; label: string }[] = [
  { id: 'basic', label: 'Básico' },
  { id: 'balanced', label: 'Intermedio' },
  { id: 'advanced', label: 'Avanzado' },
];
const presetLabel = (id: MemoryPreset) => presetLabels.find(p => p.id === id)!.label;

function RamTab({ settings, restartRequired, onSave, snapshot }: {
  settings: AppSettings;
  restartRequired: boolean;
  onSave: (change: SettingsChange) => void;
  snapshot?: Snapshot;
}) {
  const { memory } = settings;
  const [levels, setLevels] = useState<MemoryPresets>();
  useEffect(() => { api.memoryPresets().then(setLevels).catch(() => { /* se ve sin los valores del nivel */ }); }, []);
  const [pending, setPending] = useState<MemoryPreset>();
  const advanced = memory.preset === 'advanced';
  const mode = memoryModes.find(m => m.mode === memory.mode) ?? memoryModes[0];
  const ram = levels?.machineRam ?? 0;
  // El techo manual puede llegar a la RAM del equipo.
  const sharedValues = [0, ...Array.from({ length: Math.max(1, Math.floor(ram / GB)) }, (_, i) => (i + 1) * GB)];
  if (memory.sharedRam && !sharedValues.includes(memory.sharedRam)) sharedValues.push(memory.sharedRam);
  sharedValues.sort((a, b) => a - b);
  const sharedRow: RamRowDef = {
    key: 'sharedRam',
    label: 'Techo de RAM de toda la copia',
    hint: memory.mode === 'bounded'
      ? 'Automático: toda la RAM del sistema menos la reserva. En acotado mandan los topes por dispositivo; el techo solo evita pasarse de la RAM del equipo'
      : 'Automático: toda la RAM del sistema menos la reserva. Un valor manual limita cuánto puede sumar toda la copia a la vez',
    values: sharedValues,
    zeroLabel: ram > memory.keepFreeRam ? `Automático (${formatBytes(ram - memory.keepFreeRam)})` : 'Automático',
  };
  const level = (id: MemoryPreset) => levels?.presets.find(p => p.preset === id);
  const preset = level(memory.preset);

  // Desde Avanzado con valores propios se avisa antes de descartarlos.
  const choose = (id: MemoryPreset) => {
    if (id === memory.preset) return;
    const to = level(id);
    const differs = to && (memory.mode !== to.mode || memory.sharedRam !== to.sharedRam || memory.processRam !== to.processRam
      || memory.extraRam !== to.extraRam || memory.keepFreeRam !== to.keepFreeRam || memory.limitRam !== to.limitRam);
    if (advanced && differs) setPending(id);
    else onSave({ memory: { preset: id } });
  };

  return (
    <div className="page wide" role="tabpanel">
      <div className="ramhead">
        <h2>Memoria</h2>
        <div className="segmini" role="group" aria-label="Nivel de ajustes de memoria">
          {presetLabels.map(p => (
            <button key={p.id} type="button" className={memory.preset === p.id ? 'chip on' : 'chip'} aria-pressed={memory.preset === p.id}
              onClick={() => choose(p.id)}>{p.label}</button>
          ))}
        </div>
      </div>
      {snapshot && <p className="mute note">Ahora: {formatBytes(snapshot.ramInUse)} en uso de {formatBytes(snapshot.ramCapacity)}</p>}
      {restartRequired && <p className="mute note">Hay cambios que se aplican al reiniciar la app.</p>}
      {levels && levels.recommended !== memory.preset && (
        <p className="mute note">Este equipo tiene {formatBytes(ram)} de RAM: se recomienda <b>{presetLabel(levels.recommended)}</b>.</p>
      )}

      {advanced ? (
        <>
          <h2 className="sp">Reparto</h2>
          <div className="devlist">
            <label className="dev">
              <Icon name="stack" size={16} />
              <div className="dinfo">
                <span>Modo</span>
                <small>{mode.hint}</small>
              </div>
              <Dropdown label="Reparto de la memoria" value={memory.mode} onChange={v => onSave({ memory: { mode: v } })}
                options={memoryModes.map(m => ({ value: m.mode, label: m.label }))} />
            </label>
          </div>

          <h2 className="sp">Por dispositivo</h2>
          <div className="devlist">
            {deviceRamRows.map(row => <RamRow key={row.key} row={row} settings={settings} onSave={onSave} />)}
            <label className="dev">
              <Icon name="stack" size={16} />
              <div className="dinfo">
                <span>Limitar uso de la RAM por dispositivo</span>
                <small>Ningún dispositivo pasa de su RAM más la extra, ni a mitad de un fichero: el lector lo espera. Usa menos memoria, pero un dispositivo lento frena más a los rápidos</small>
              </div>
              <button className="switch" role="switch" aria-checked={memory.limitRam} aria-label="Limitar uso de la RAM"
                onClick={e => { e.preventDefault(); onSave({ memory: { limitRam: !memory.limitRam } }); }} />
            </label>
          </div>

          <h2 className="sp">Toda la copia</h2>
          <div className="devlist">
            <RamRow row={sharedRow} settings={settings} onSave={onSave} />
            <RamRow row={freeRamRow} settings={settings} onSave={onSave} />
          </div>
          <p className="mute note">El techo total se aplica al reiniciar; los topes por dispositivo, al momento. Al volver a un nivel se aplican sus valores.</p>
        </>
      ) : preset && (
        <>
          <h2 className="sp">{presetLabel(preset.preset)} · valores del nivel</h2>
          <div className="presetbox">
            <span>Modo</span><b>{memoryModes.find(m => m.mode === preset.mode)?.label}</b>
            <span>Techo</span><b>{formatBytes(preset.sharedRam)}</b>
            <span>Por dispositivo</span><b>{formatBytes(preset.processRam)}{preset.extraRam ? ` + ${formatBytes(preset.extraRam)} extra` : ', sin extra'}</b>
            <span>Reserva del sistema</span><b>{formatBytes(preset.keepFreeRam)}</b>
            <span>Limitar RAM</span><b>{preset.limitRam ? 'Sí' : 'No'}</b>
          </div>
          <p className="mute note">Para cambiar el modo o cualquier tope, pasa a Avanzado.</p>
        </>
      )}

      {pending && (
        <Confirm
          text={`Se aplica ${presetLabel(pending)}`}
          detail="Se descartan los ajustes actuales de memoria y se usan los valores del nivel."
          yes="Aplicar"
          onYes={() => { setPending(undefined); onSave({ memory: { preset: pending } }); }}
          onNo={() => setPending(undefined)}
        />
      )}
    </div>
  );
}

const indexModes: { mode: Ahead; label: string; hint: string }[] = [
  { mode: 'off', label: 'No', hint: 'Cada visita lee el dispositivo' },
  { mode: 'root', label: 'Solo la raíz', hint: 'Solo la carpeta que abres; lo de dentro se lee al entrar' },
  { mode: 'two', label: 'Dos niveles', hint: 'La carpeta que abres y un nivel más' },
  { mode: 'full', label: 'Todo el dispositivo', hint: 'Se recorre de fondo, poco a poco' },
];

const skipExamples: Record<GroupKey, string> = { disks: 'Juegos', memories: 'Backup', phones: 'Xiaomi' };

function IndexTab({ settings, onSave }: { settings: AppSettings; onSave: (change: SettingsChange) => void }) {
  const [id, setId] = useState<GroupKey>(() => deviceGroups.find(g => g.key === localStorage.getItem('indexCategory'))?.key ?? 'disks');
  const choose = (k: GroupKey) => { setId(k); localStorage.setItem('indexCategory', k); };
  const k = deviceGroups.find(x => x.key === id)!;
  const view = settings.explorer[id];
  const mode = indexModes.find(m => m.mode === view.ahead) ?? indexModes[1];
  const virtual = view.fromMemory;
  return (
    <div className="page wide" role="tabpanel">
      <div className="ramhead">
        <h2>Indexado</h2>
        <div className="segmini" role="group" aria-label="Tipo de dispositivo">
          {deviceGroups.map(x => (
            <button key={x.key} type="button" className={x.key === id ? 'chip on' : 'chip'}
              aria-pressed={x.key === id} onClick={() => choose(x.key)}>{x.label}</button>
          ))}
        </div>
      </div>
      <p className="mute">Cuánto recuerda el explorador de {k.label.toLowerCase()}.</p>
      <div className="devlist">
        <div className="dev">
          <Icon name={k.icon} size={16} />
          <div className="dinfo">
            <span>Profundidad</span>
            <small>{mode.hint}</small>
          </div>
          <Dropdown label={`Indexado: ${k.label}`} value={view.ahead} onChange={v => onSave({ explorer: { [id]: { ahead: v } } })}
            options={indexModes.map(m => ({ value: m.mode, label: m.label }))} />
        </div>
        <div className="dev">
          <Icon name="search" size={16} />
          <div className="dinfo">
            <span>Explorador virtual</span>
            <small>{virtual ? 'Navega desde la memoria; solo lee la carpeta que aún no conoce' : 'Relee el dispositivo al navegar'}</small>
          </div>
          <button className="switch" role="switch" aria-checked={virtual} aria-label={`Explorador virtual: ${k.label}`}
            onClick={() => onSave({ explorer: { [id]: { fromMemory: !virtual } } })} />
        </div>
      </div>
      <SkipList key={id} group={id} settings={settings} onSave={onSave} />
    </div>
  );
}

/** Carpetas que no se indexan en ese tipo: vienen las de sistema; se quitan o se añaden. */
function SkipList({ group, settings, onSave }: { group: GroupKey; settings: AppSettings; onSave: (change: SettingsChange) => void }) {
  const { skip: folders, hideSkipped: hide } = settings.explorer[group];
  const { label } = deviceGroups.find(g => g.key === group)!;
  const [name, setName] = useState('');
  const save = (skip: string[] | null) => onSave({ explorer: { [group]: { skip } } });
  const add = () => {
    const clean = name.trim().replace(/^[\\/]+|[\\/]+$/g, '');
    if (clean.length > 0 && !folders.some(f => f.toLowerCase() === clean.toLowerCase())) save([...folders, clean]);
    setName('');
  };
  return (
    <>
      <div className="ramhead">
        <h2 className="sp">Carpetas que no se indexan</h2>
        <button className="dbtn" onClick={() => save(null)}>Restaurar la lista</button>
      </div>
      <p className="mute">Al entrar en ellas se leen igual.</p>
      <div className="devlist">
        <div className="dev">
          <Icon name={hide ? 'eyeOff' : 'eye'} size={16} />
          <div className="dinfo">
            <span>Ocultar en el explorador</span>
            <small>{hide ? 'No se ven; el ojo del explorador las enseña un momento' : 'Se ven como las demás'}</small>
          </div>
          <button className="switch" role="switch" aria-checked={hide} aria-label={`Ocultar en el explorador: ${label}`}
            onClick={() => onSave({ explorer: { [group]: { hideSkipped: !hide } } })} />
        </div>
        {folders.map(f => (
          <div className="dev" key={f}>
            <Icon name="folder" size={16} />
            <div className="dinfo"><span>{f}</span></div>
            <button className="dbtn" aria-label={`Indexar ${f}`} onClick={() => save(folders.filter(x => x !== f))}>Quitar</button>
          </div>
        ))}
        <div className="dev">
          <Icon name="folder" size={16} />
          <input className="txtin" type="text" placeholder={`Otra carpeta, por ejemplo ${skipExamples[group]}`} aria-label={`Carpeta que no se indexa: ${label}`}
            value={name} onChange={e => setName(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') add(); }} />
          <button className="dbtn" onClick={add} disabled={name.trim().length === 0}>Añadir</button>
        </div>
      </div>
    </>
  );
}

const moveRemovals: { value: MoveRemoval; label: string; hint: string }[] = [
  { value: 'recycle', label: 'A la papelera', hint: 'El origen se puede recuperar de la papelera' },
  { value: 'delete', label: 'Borrar', hint: 'El origen se borra directamente, sin pasar por la papelera' },
];

const blockMemories: { value: BlockMemory; label: string; hint: string }[] = [
  { value: 'managed', label: 'Del runtime', hint: 'La RAM vuelve al sistema con una limpieza de memoria · al reiniciar' },
  { value: 'native', label: 'Nativos', hint: 'Fuera del recolector: la RAM vuelve en el acto, sin pausas · al reiniciar' },
];

const repeats: { value: RepeatedFiles; label: string; hint: string }[] = [
  { value: 'skipAcrossDrops', label: 'No repetir', hint: 'Si ya se copió con otra tirada de esta sesión, se omite. Una carpeta tirada llega siempre entera' },
  { value: 'copyEveryPath', label: 'Copiar en cada una', hint: 'Se copia en todas las carpetas donde caiga' },
  { value: 'skipAlways', label: 'Una sola vez', hint: 'Una vez por dispositivo, también dentro de una misma carpeta tirada' },
];

/** Los minutos que se ofrecen (0: sin límite), con el que haya puesto. */
const pauseLimits = (now: number | null) => [...new Set([0, 5, 15, 30, 60, 120, 240, now ?? 0])].sort((a, b) => a - b);

const themes: { value: Theme; label: string; hint: string }[] = [
  { value: 'system', label: 'Del sistema', hint: 'Claro u oscuro, como el sistema' },
  { value: 'light', label: 'Claro', hint: 'Siempre claro' },
  { value: 'dark', label: 'Oscuro', hint: 'Siempre oscuro' },
];

/** Una fila de General: icono, nombre, una línea de pista y su control. */
function Row({ icon, label, hint, children }: { icon: IconName; label: string; hint: string; children: React.ReactNode }) {
  return (
    <label className="dev">
      <Icon name={icon} size={16} />
      <div className="dinfo"><span>{label}</span><small>{hint}</small></div>
      {children}
    </label>
  );
}

function GeneralTab({ settings, restartRequired, onSave }: { settings: AppSettings; restartRequired: boolean; onSave: (change: SettingsChange) => void }) {
  const [theme, chooseTheme] = useState<Theme>(savedTheme);
  const [sidebarTexts, setSidebarTexts] = useSidebarTexts();
  const [recentCount, setRecentCount] = useRecentCount();
  const themeInfo = themes.find(t => t.value === theme) ?? themes[0];
  const removal = moveRemovals.find(m => m.value === settings.general.moveRemoval) ?? moveRemovals[0];
  const { general, files, devices, explorer, memory } = settings;
  const toggle = (on: boolean, label: string, change: SettingsChange) => (
    <button className="switch" role="switch" aria-checked={on} aria-label={label}
      onClick={e => { e.preventDefault(); onSave(change); }} />
  );

  return (
    <div className="page wide" role="tabpanel">
      <h2>General</h2>
      <div className="devlist">
        <Row icon="theme" label="Tema" hint={themeInfo.hint}>
          <Dropdown label="Tema" value={theme} onChange={v => { chooseTheme(v as Theme); setTheme(v as Theme); }}
            options={themes.map(t => ({ value: t.value, label: t.label }))} />
        </Row>
        <Row icon="sidebar" label="Barra lateral con textos"
          hint={`Iconos y nombres, como en el Finder, con la ventana de al menos ${SIDEBAR_TEXT_MIN_WIDTH} px. Más estrecha, solo iconos`}>
          <button className="switch" role="switch" aria-checked={sidebarTexts} aria-label="Barra lateral con textos"
            onClick={e => { e.preventDefault(); setSidebarTexts(!sidebarTexts); }} />
        </Row>
        <Row icon="clock" label="Recientes en la barra" hint="Cuántas de las últimas tiradas se ven en la barra lateral; todas, en Hoy">
          <Dropdown label="Recientes en la barra" value={String(recentCount)} onChange={v => setRecentCount(Number(v))}
            options={RECENT_COUNTS.map(n => ({ value: String(n), label: String(n) }))} />
        </Row>
        <Row icon="modeMove" label="Al mover, el origen" hint={removal.hint}>
          <Dropdown label="Al mover, el origen" value={removal.value} onChange={v => onSave({ general: { moveRemoval: v } })}
            options={moveRemovals.map(m => ({ value: m.value, label: m.label }))} />
        </Row>
        {isLinux && (
          <Row icon="usb" label="Montar solos los discos USB"
            hint={devices.autoMount ? 'Lo que se enchufa sin montar se monta y sale en Destinos' : 'Solo lo que el sistema ya montó'}>
            {toggle(devices.autoMount, 'Montar solos los discos USB', { devices: { autoMount: !devices.autoMount } })}
          </Row>
        )}
      </div>

      <h2 className="sp">Si ya está en el destino</h2>
      <div className="devlist">
        <Row icon="check" label="Fichero que ya está igual"
          hint={files.skipIdentical ? 'Mismo tamaño y fecha: se omite, no hace falta copiarlo otra vez' : 'Se sobrescribe siempre, aunque sea el mismo'}>
          <Dropdown label="Fichero que ya está igual" value={files.skipIdentical ? 'skip' : 'overwrite'} onChange={v => onSave({ files: { skipIdentical: v === 'skip' } })}
            options={[{ value: 'skip', label: 'Omitir' }, { value: 'overwrite', label: 'Sobrescribir' }]} />
        </Row>
        <Row icon="file" label="Otro fichero con el mismo nombre y carpeta"
          hint={files.conflicts === 'replace'
            ? 'Queda el último que se tira'
            : 'Si el que está se copió en esta sesión, se queda y el nuevo se omite. Lo que ya había de antes se sobrescribe'}>
          <Dropdown label="Otro fichero con el mismo nombre y carpeta" value={files.conflicts} onChange={v => onSave({ files: { conflicts: v } })}
            options={[{ value: 'replace', label: 'Sobrescribir' }, { value: 'keepFirst', label: 'Dejar el primero' }]} />
        </Row>
        <Row icon="files" label="El mismo fichero en otra carpeta" hint={repeats.find(r => r.value === files.repeats)?.hint ?? repeats[0].hint}>
          <Dropdown label="El mismo fichero en otra carpeta" value={files.repeats} onChange={v => onSave({ files: { repeats: v } })}
            options={repeats.map(r => ({ value: r.value, label: r.label }))} />
        </Row>
      </div>

      <h2 className="sp">Copia</h2>
      {restartRequired && <p className="mute note warn">Hay cambios que se aplican al reiniciar la app.</p>}
      <div className="devlist">
        <Row icon="files" label="Ficheros pequeños en discos"
          hint={files.smallFiles === 'direct'
            ? 'Cada disco copia él mismo los suyos, de uno en uno. Celulares y memorias, siempre con su lector'
            : 'Por el lector, como los grandes. Celulares y memorias, siempre con su lector'}>
          <Dropdown label="Ficheros pequeños en discos" value={files.smallFiles} onChange={v => onSave({ files: { smallFiles: v } })}
            options={[{ value: 'direct', label: 'Copia directa' }, { value: 'shared', label: 'Por el lector' }]} />
        </Row>
        <Row icon="file" label="Pequeño es hasta" hint="Al conectar cada dispositivo">
          <Dropdown label="Pequeño es hasta" value={files.smallFileLimit} onChange={v => onSave({ files: { smallFileLimit: v } })}
            options={[256, 512, 1024, 2048, 4096, 8192].map(kb => ({ value: kb * 1024, label: formatBytes(kb * 1024) }))} />
        </Row>
        <Row icon="phone" label="Pausar un celular (MTP)"
          hint={devices.phonePause === 'nextFile'
            ? 'Termina el fichero que está copiando y suelta el celular: tarda más en pararse, pero Windows y el explorador lo pueden usar'
            : 'Se para en el momento y sigue desde ahí, pero el celular queda ocupado mientras dura la pausa: Windows puede decir «en uso» y crear o borrar esperan'}>
          <Dropdown label="Pausar un celular (MTP)" value={devices.phonePause} onChange={v => onSave({ devices: { phonePause: v } })}
            options={[{ value: 'now', label: 'Al momento' }, { value: 'nextFile', label: 'Al terminar el fichero' }]} />
        </Row>
        <Row icon="clock" label="Límite de la pausa"
          hint={general.pauseMinutes
            ? 'Una pausa olvidada se quita sola al pasar ese tiempo, y la copia sigue'
            : 'La pausa dura hasta que la quites'}>
          <Dropdown label="Límite de la pausa" value={general.pauseMinutes ?? 0} onChange={v => onSave({ general: { pauseMinutes: v === 0 ? null : v } })}
            options={pauseLimits(general.pauseMinutes).map(v => ({ value: v, label: v === 0 ? 'Sin límite' : v < 60 ? `${v} min` : `${v / 60} h` }))} />
        </Row>
        <Row icon="computer" label="Que el equipo no se duerma"
          hint={`${general.keepAwake ? 'Sigue despierto mientras quede algo por copiar; la pantalla sí puede apagarse' : 'Se duerme cuando toque, también a mitad de una copia'} · al reiniciar`}>
          {toggle(general.keepAwake, 'Que el equipo no se duerma', { general: { keepAwake: !general.keepAwake } })}
        </Row>
        <Row icon="retry" label="«No caben» entra solo" hint={files.autoRequeueNoRoom ? 'Lo que no cupo se copia en cuanto hay sitio' : 'Solo a mano, desde la lista «No caben»'}>
          {toggle(files.autoRequeueNoRoom, '«No caben» entra solo', { files: { autoRequeueNoRoom: !files.autoRequeueNoRoom } })}
        </Row>
        <Row icon="file" label="Ficheros vacíos" hint={files.copyEmptyFiles ? 'Se copian · al reiniciar' : 'Se omiten (suelen ser restos) · al reiniciar'}>
          {toggle(files.copyEmptyFiles, 'Copiar ficheros vacíos', { files: { copyEmptyFiles: !files.copyEmptyFiles } })}
        </Row>
        <Row icon="stack" label="Trozo compartido" hint="Lo que lee de una vez el lector de cada origen · al reiniciar">
          <Dropdown label="Trozo compartido" value={files.sharedChunk} onChange={v => onSave({ files: { sharedChunk: v } })}
            options={[1, 2, 4, 7, 8, 16].map(v => ({ value: v * MB, label: `${v} MB` }))} />
        </Row>
        <Row icon="stack" label="Búferes de copia" hint={blockMemories.find(b => b.value === memory.blocks)?.hint ?? blockMemories[0].hint}>
          <Dropdown label="Búferes de copia" value={memory.blocks} onChange={v => onSave({ memory: { blocks: v } })}
            options={blockMemories.map(b => ({ value: b.value, label: b.label }))} />
        </Row>
        <Row icon="retry" label="Validez de la sesión" hint="Un dispositivo que vuelve dentro de este tiempo recupera su sesión con lo copiado · al reiniciar">
          <Dropdown label="Validez de la sesión" value={general.sessionHours} onChange={v => onSave({ general: { sessionHours: v } })}
            options={[1, 6, 12, 24, 48, 72, 168].map(v => ({ value: v, label: v < 24 ? `${v} h` : v === 24 ? '24 h (1 día)' : `${v / 24} días` }))} />
        </Row>
        <Row icon="search" label="Vigilar carpetas" hint="El explorador se entera solo de los cambios · al reiniciar">
          {toggle(explorer.watchOutside, 'Vigilar carpetas', { explorer: { watchOutside: !explorer.watchOutside } })}
        </Row>
        <Row icon="trash" label="Anotar lo borrado fuera" hint="En Hoy, lo que se borra desde fuera de la app · al reiniciar">
          {toggle(explorer.recordOutsideDeletes, 'Anotar lo borrado fuera', { explorer: { recordOutsideDeletes: !explorer.recordOutsideDeletes } })}
        </Row>
        <Row icon="download" label="Anotar lo copiado fuera" hint="En Hoy, lo que llega desde fuera de la app · al reiniciar">
          {toggle(explorer.recordOutsideCopies, 'Anotar lo copiado fuera', { explorer: { recordOutsideCopies: !explorer.recordOutsideCopies } })}
        </Row>
      </div>
    </div>
  );
}
