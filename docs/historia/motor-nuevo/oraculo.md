# Oráculo del motor nuevo

Los 390 tests de `tests/Xpress.Engine.Copy.Tests` describen lo que hace hoy el motor. Cada uno se
asigna a la fase del plan (`plan-motor-nuevo.md`, §5) en la que el motor nuevo tiene que cumplirlo.
Al portarlo se escribe como escenario del arnés diferencial (`tests/Xpress.Engine.Copy.Next.Tests/Oracle`)
con **las mismas aserciones**, y corre contra el motor viejo y el nuevo.

Si un test describe varias features, va a la fase de la última que necesita.

## Por fase

| Fase | Ficheros de tests | Tests |
|---|---|---:|
| F1 Copiar a un disco | `CopyTests` 8, `StructureTests` 6, `EmptyFileTests` 2, `ValidateTests` 5, `Recipes` 7 (cada receta se vuelve a pasar en la fase de su feature) | 28 |
| F2 Varios discos | `SmallFileCopyTests` 11, `ThrottleTests` 1, `MemoryModeTests` 5, `MemoryPresetTests` 9, `BlockMemoryTests` 7, `BlockMemoryBenchmarks` 1, `PickOrderTests` 3, `SpeedTests` 9, `PerformanceTests` 9, `StressTests` 1, `CopyTests` 2 | 58 |
| F3 Controlar | `WorkListTests` 9, `PauseStateTests` 7, `JobProgressTests` 8, `DeleteCancelTests` 5, `ListScaleTests` 1, `CopyTests` 4 | 34 |
| F4 Fallos | `ResilienceTests` 4, `HardeningTests` 13, `StallTests` 7, `NetworkTests` 5, `ProgressAfterFailureTests` 3, `CopyTests` 1 | 33 |
| F5 Desconexión | `DisconnectTests` 13, `RealDisconnectTests` 1, `SessionMarkerTests` 8, `DeviceNameTests` 2, `AliasTests` 2 | 26 |
| F6 No cabe | `NoRoomTests` 15, `FreeSpaceSamplingTests` 6 | 21 |
| F7 Mover | `MoveTests` 16, `RemoveDroppedTests` 9 | 25 |
| F8 Sincronizar y clonar | `SyncTests` 11, `RecopyTests` 13, `PauseAllCloneTests` 6 | 30 |
| F9 Sesión | `JournalTests` 10, `PhoneSessionTests` 3 | 13 |
| F10 Otro toca el disco mientras se copia | `DeleteWhileCopyingTests` 4 | 4 |
| F15 Explorador, en su librería | `ExplorerTests` 37, `BrowserDriverTests` 6 | 43 |
| F11 Progreso y lectores | `TargetSpeedTests` 1, `HistoryTests` 6, `ReaderControlTests` 4, `ReaderHelpTests` 4, `ReaderSwitchTests` 5, `LocalizationTests` 12 | 32 |
| F12 MTP y drivers | `DriverContractTests` 3, `TargetDriverTests` 19, `MtpRootTests` 4, `ExtensibilityTests` 9, `UnbufferedTests` 4 | 39 |
| F13 Corte | `FacadeTests` 4 | 4 |
| **Total** | | **390** |

`StressTests` es un solo test con muchas comprobaciones: entra en F2 con los invariantes de lectores y
se amplía en cada fase con los de esa fase.

## F1, test a test

| Test viejo | Escenario | Estado |
|---|---|---|
| `CopyTests.Defaults_copy_a_folder_to_two_targets` | `A_folder_lands_whole_and_identical` (un disco; dos en F2) | portado |
| `CopyTests.Partial_files_in_the_origin_are_never_copied` | `Partial_files_in_the_origin_are_never_copied` | portado |
| `CopyTests.Last_write_time_is_preserved` | `The_date_of_each_file_is_kept` | portado |
| `CopyTests.Second_run_skips_identical_files` | `Copying_again_skips_what_is_already_identical` | portado |
| `CopyTests.Changed_file_is_copied_again_and_replaced_safely` | `A_changed_file_is_copied_again_and_replaced` | portado |
| `CopyTests.FilesOnly_flattens_and_skips_name_collisions` | `Flattening_never_overwrites_a_file_with_the_same_name` | portado |
| `CopyTests.Impossible_configurations_are_rejected_clearly` | `A_target_whose_root_does_not_exist_is_rejected_and_never_created` (la raíz) y `OptionsTests.Copy_rejects_a_throw_without_paths_or_targets`; lo de RAM y trozos, F2 | portado (lo de F1) |
| `CopyTests.Defaults_match_the_design` | `OptionsTests.Defaults_match_the_design` (estructura, idénticos ±100 s, vacíos); memoria, trozos, lectura y reintentos se añaden en su fase | portado (lo de F1) |
| `CopyTests.Shared_and_isolated_targets_…`, `Tiny_shared_ram_…` | F2 | — |
| `CopyTests.Cancelled_file_…`, `Paused_targets_…`, `Shared_target_paused_…`, `Files_can_be_added_…` | F3 | — |
| `CopyTests.Write_error_is_retried_…` | F4 | — |
| `StructureTests.What_you_throw_lands_where_the_Copier_puts_it` (30 filas) | `What_is_thrown_lands_where_the_Copier_puts_it` | portado |
| `StructureTests.Each_target_can_have_its_own_structure_…` | igual | portado |
| `StructureTests.Two_files_with_the_same_name_never_overwrite_each_other` | `Flattening_never_overwrites_…` | portado |
| `StructureTests.Delivered_files_are_recorded_by_their_path_…` | `Delivered_files_are_recorded_by_their_path_in_the_target` (arnés, los dos motores) | portado |
| `StructureTests.A_bad_custom_folder_name_is_rejected`, `A_custom_folder_can_have_subfolders` | `OptionsTests` (solo motor nuevo: es validación de su API) | portados |
| `EmptyFileTests` (2) | `Empty_files_are_skipped_…`, `Empty_files_are_copied_when_asked` | portados |
| `ValidateTests` (5) | Todo lo que validan (RAM, trozos, reintentos, telemetría, lectura aislada, «mover» con espejo) son opciones de F2, F4, F7, F8 y F11: cada caso entra con su opción | en su fase |
| `Recipes` (7) | cada receta en la fase de su feature | — |

Además, sin test viejo equivalente: `OptionsTests.The_same_root_twice_is_the_same_target`,
`Reasons_come_in_the_language_of_the_engine`, `Closing_the_engine_ends_every_job` e
`InventoryStateTests` (una ruta nunca cuenta dos veces).

Pendiente de asignar: `Structure.Inside` y `Structure.Within` (soltar en una carpeta del explorador)
no están en la tabla del Copier; van en F10 (deciden dónde cae lo copiado: son del motor).

## F2, primera parte (F2a): leer una vez para varios discos

Hecho: lector compartido por volumen de origen, un carril por destino, pequeños directos por destino,
destinos aislados y la cadena de escritura de cada destino. Las decisiones están en
`Features/Dispatch` (puras, en el coordinador) y la E/S en `Features/Pipeline` (`SharedReadWorker`,
`SmallFileWorker`, `Lane`, `Block`, `BlockPool`, `TargetChains`).

| Test viejo | Dónde | Estado |
|---|---|---|
| `SmallFileCopyTests.By_default_each_target_copies_its_small_files_whole_one_after_another_in_order` | `DispatchTests.Small_files_are_copied_by_each_target_one_at_a_time_in_order` | portado (regla) |
| `SmallFileCopyTests.Shared_small_files_are_read_once_for_every_target`, `Files_above_the_limit_go_through_the_reader_…` | `ManyDisksScenarios.Small_files_land_the_same_…` (lo que llega) y `DispatchTests.A_file_is_read_once_for_every_ready_target` (una lectura) | portado |
| `SmallFileCopyTests.Isolated_targets_keep_their_own_reading_and_writing` | `ManyDisksScenarios.Shared_and_isolated_disks_get_the_same`, `DispatchTests.An_isolated_target_…` | portado |
| `PerformanceTests.A_fast_target_does_not_wait_for_a_slow_one` | `DispatchTests.A_target_with_its_ram_full_does_not_join_the_next_read` (regla); con un disco lento de verdad, cuando haya drivers (F12) o ganchos de E/S | en parte |
| `PerformanceTests.Block_buffers_are_reused_during_the_copy_and_released_when_idle` | `BlockPoolTests` | portado |
| `StressTests` (un lector por volumen) | `DispatchTests.A_volume_never_has_two_reads_at_once_but_two_volumes_do` | regla portada; el estrés, pendiente |
| `CopyTests.Defaults_copy_a_folder_to_two_targets` | `ManyDisksScenarios.The_same_folder_lands_whole_on_three_disks` | portado |

## F2, segunda parte (F2b): la memoria

Hecho: `EngineOptions.Memory` (modos acotado y rendimiento, techo de RAM, RAM por destino y extra,
reserva de RAM libre, «limitar RAM», búferes nativos) y los tres niveles (`MemoryPresets`), en
`Contract/Memory.cs`. La feature `Features/Memory` es la dueña de los valores vigentes y los cambia en
marcha (`ApplyMemory` → `MemoryChanged`) y mira cada segundo la RAM libre del sistema (`FreeRamChanged`).
El techo se decide **antes** de leer: el reparto reserva la RAM de cada lectura (`ReadRamRules`) y una
lectura que no cabe no empieza; si está sola, empieza con lo que haya. Durante la lectura, el lector
solo gasta su reserva (`ReadBudget`) y solo espera a sus propios carriles. La reserva de RAM libre del
sistema es la única espera por sondeo del motor. Lo de cada sistema (RAM libre, `fsync`, volúmenes)
está en `Platforms/<Sistema>/`. El freno de diagnóstico es `EngineServices.Throttle`.

| Test viejo | Dónde | Estado |
|---|---|---|
| `MemoryModeTests.Bounded_stops_the_reader_at_the_slow_targets_ram` | `MemoryScenarios.Bounded_stops_the_reader_at_the_slow_disks_ram` | portado (los dos motores) |
| `MemoryModeTests.Throughput_lets_the_reader_run_past_the_targets_ram` | `MemoryScenarios.Throughput_lets_the_reader_run_past_the_disks_ram` | portado (los dos motores) |
| «limitar RAM» (`SharedReader`, sin test propio) | `MemoryScenarios.Limiting_ram_bounds_the_disk_even_when_the_file_fits`, `DispatchTests.With_limited_ram_…` | nuevo |
| la RAM de cada lectura, decidida antes (sin test viejo: el viejo no lo hace) | `ReadRamRulesTests`, `DispatchTests.A_read_that_does_not_fit_in_the_ram_waits_before_starting`, `A_disk_takes_reads_from_two_volumes_when_the_ram_allows` | nuevo |
| la reserva de RAM libre (sin test propio) | `MemoryScenarios.Without_free_ram_the_reader_goes_one_chunk_at_a_time_and_finishes` | nuevo |
| `MemoryModeTests` del pool por clases de tamaño y `Maintenance_…` | no aplica: el motor nuevo solo guarda trozos enteros y suelta los guardados al quedarse sin trabajo | descartado |
| `MemoryPresetTests` (todos) | `Features/MemoryTests` | portado |
| `BlockMemoryTests.A_native_copy_…_frees_everything` | `MemoryScenarios.A_native_copy_is_identical_and_frees_everything` | portado (los dos motores) |
| `BlockMemoryTests` del pool nativo | `BlockPoolTests` (nativo y gestionado) | portado |
| `ThrottleTests.The_throttle_sees_reads_and_writes` | `MemoryScenarios.The_io_tap_sees_reads_and_writes` | portado (los dos motores) |
| `StressTests` (lectores y RAM) | `MemoryScenarios.Two_source_volumes_with_a_tiny_ram_ceiling_never_hang` | solo el nuevo (ver abajo) |

Diferencias con el motor viejo:
- **El viejo se cuelga** con dos volúmenes de origen y el techo de RAM lleno, en los dos modos
  (`Two_source_volumes_with_a_tiny_ram_ceiling_never_hang`, siempre, 21-12-2026). Un lector llena el
  techo con trozos para un disco que aún escribe lo del otro volumen, y el otro lector ya no consigue
  RAM para acabarlo: el viejo empieza la lectura sin saber si tendrá RAM para acabarla. En la app podría
  pasar con Básico (2 GB de techo, 512 MB por disco) copiando desde dos orígenes a varios discos. El
  nuevo decide antes: cada lectura reserva su RAM al empezar y, si no cabe, espera sin empezar. Dos
  lectores pueden repartir al mismo disco cuando la RAM lo permite. El viejo está congelado y no se ha
  tocado.
- Con búferes nativos, el viejo guarda la memoria hasta el reposo; el nuevo la suelta en cuanto no hay
  lecturas ni trozos en uso. Con búferes gestionados no se fuerza el recolector (el viejo sí lo hacía
  en su mantenimiento): la RAM la recoge el recolector cuando quiere.
- «Limitar RAM» no cambia cuántos ficheros recibe un disco: mientras le quepan en su RAM, uno tras otro, como el viejo.
  Hasta el 22-12-2026 aquí recibía uno cada vez: fue una decisión que nadie pidió. Cuenta lo leído y aún sin escribir.

Pendiente, con su porqué:
- `SpeedTests` y `PerformanceTests.The_snapshot_shows_what_each_reader_is_doing`: la foto y las
  velocidades; van con F11 (Progress).
- `PickOrderTests`: portado en F3b.
- `SmallFileCopyTests` de reintentos, desconexión, teléfonos y sin caché: F4, F5 y F12.
- `PerformanceTests.A_fast_target_does_not_wait_for_a_slow_one` con un disco lento de verdad: ya se
  puede con el freno; se añade con los escenarios de pausa (F3).

Medidas tras F2b (21-12-2026, Mac con SSD, Debug, mejor de tres rondas): 2 GB a 1 disco 0,56 / 0,57 s;
2 GB a 3 discos 1,70 / 1,75 s; 5.000 × 8 KB a 1 disco 2,73 / 1,11 s; a 3 discos 13,75 / 1,50 s;
mezcla a 3 discos 3,44 / 1,32 s (viejo / nuevo). Sin cambios respecto a F2a.

## F3, primera parte (F3a): pausar, cancelar y añadir

Hecho: la feature `Features/Pause` (dueña de la pausa de cada disco y de la general; publica
`TargetGateChanged` con «puede empezar» y «debe parar»), los testigos de escritura (`WriteTokens`: parar
un disco o un fichero corta su escritura y el parcial se quita), cancelar un fichero, un disco o la
tirada (`Features/Transfers`), devolver a la cola en su orden lo cortado por una pausa, y añadir rutas a
una tirada abierta (`CopyJob.AddAsync`; terminada, error). La fachada gana `Pause`, `Resume`,
`PauseAll`, `ResumeAll`, `IsPausedAsync`, `Cancel` y `CancelFile`.

| Test viejo | Dónde | Estado |
|---|---|---|
| `PauseStateTests` (tabla de estados) | `Features/PauseRulesTests` | portado |
| `PauseAllCloneTests.Pause_all_…` | `ControlScenarios.Pause_all_stops_every_disk_and_resume_finishes` | portado (los dos motores) |
| `PauseAllCloneTests.A_target_paused_by_itself_…` | `ControlScenarios.A_disk_paused_by_itself_stays_paused_after_resume_all` | portado (los dos motores) |
| `CopyTests.Paused_targets_…`, `Shared_target_paused_…` | `ControlScenarios.Pausing_a_disk_now_cuts_its_file_and_the_other_goes_on`, `Pausing_a_disk_at_the_next_file_starts_nothing_new` | portado (los dos motores) |
| `JobProgressTests` (cancelar) | `ControlScenarios.Cancelling_a_disk_cancels_what_it_has_left`, `Cancelling_the_job_mid_copy_ends_it_cleanly` | portado (los dos motores) |
| `CopyTests.Files_can_be_added_…` | `ControlScenarios.Adding_while_copying_lands_everything_in_the_same_job`, `Adding_to_a_finished_job_fails` | portado (los dos motores) |

Nota: «pausar al siguiente fichero» termina **lo que el disco tiene en curso**. Con ficheros grandes y
RAM de sobra, el lector compartido puede haber leído ya varios para ese disco, y todos cuentan como en
curso; los dos motores hacen lo mismo. El escenario usa pequeños para ver el corte.

## F3, segunda parte (F3b): la lista de trabajo y el orden

Hecho: la feature `Features/WorkList`, dueña de la lista de cada destino y de su orden (el de encolado o
el que puso el usuario; copiarse o terminar no mueve una fila). Cancelar saca el fichero de la lista;
quitar cancela lo vivo y olvida lo fallido; lo que ya está en el destino no se quita así. «Copiar
primero» mueve la fila y publica `MovedFirst`: el reparto pasa ese fichero delante en su volumen (o en
la cola del aislado). El reparto elige con el orden de Xpress (`PickRules`): lo pedido primero, la
prioridad del destino (`SetPriority`), todos sus destinos listos, más destinos y la llegada. La pausa
publica sus cambios de una vez (`TargetGatesChanged`): quitar la pausa general suelta todos los discos
antes de elegir. La fachada gana `WorkAsync`, `WorkCountAsync`, `CopyFirstAsync`, `RemoveFromWorkAsync`,
`CancelFileAsync` (contesta si estaba vivo) y `SetPriority`.

| Test viejo | Dónde | Estado |
|---|---|---|
| `WorkListTests` (ver, cancelar, quitar, copiar primero, orden, movido a mano, volver a tirar, fallido que se copia) | `WorkListScenarios` (7 escenarios) | portado (los dos motores) |
| `WorkListTests.Forgetting_delivered_files_…` | `WorkListScenarios.Forgetting_what_is_delivered_…` | portado (los dos motores) |
| `WorkListTests.Removing_a_delivered_file_that_is_no_longer_there_…` | — | es del explorador (F15) |
| `PickOrderTests` (los tres) | `WorkListScenarios.Files_go_in_arrival_order_…`, `More_disks_and_a_higher_priority_…` (también con pequeños por el lector), `Copy_first_still_jumps_ahead_…`; `Features/PickRulesTests` | portado (los dos motores) |
| `ListScaleTests` | `ListScaleScenarios` | portado (los dos motores) |

Diferencias con el motor viejo:
- La fila de un fallo dice su código (`ReasonCode`), no el texto: la interfaz pone el texto por el código.
- Con los pequeños por el lector compartido, lo del destino con más prioridad se lee antes que todo en
  el nuevo; el viejo, con la máquina cargada, a veces elige antes de que ese destino esté libre (suelta
  los discos de uno en uno al quitar la pausa general). Esa comprobación solo corre en el nuevo.
- Escala (10.000 ficheros × 3 discos, 21-12-2026, Mac): planificar 0,36 / 0,15 s; la lista 8,3 / 0,8 ms;
  contarla 0,21 / 0,00 ms (viejo / nuevo).

`DeleteCancelTests` va en F10.

Tiradas seguidas (`JobOrderScenarios`, los dos motores): las tiradas esperan en una cola (`Channel`) y un
solo lector las recorre de una en una, en el orden en que se tiraron; tirar nunca bloquea y lo tirado
después nunca se cuela delante. Antes el nuevo las recorría a la vez y una tirada pequeña adelantaba a
una grande (el escenario lo detecta). `EngineOptions.PlanBatch` (null por defecto) entrega el recorrido
por lotes para que la copia empiece antes al tirar carpetas enormes; el orden es el mismo.

Nota (21-12-2026): al quitar la pausa general, el motor viejo suelta los discos de uno en uno y, con la
máquina cargada, el orden de la cola baila (visto con 10 procesos ocupando la CPU: 1 fallo en 25 pasadas del
viejo, ninguno del nuevo). En los escenarios que salen de una pausa general
(`Copy_first_still_jumps_ahead_…`, `More_disks_and_a_higher_priority_…`) el orden completo se le exige solo al
nuevo; el del viejo lo vigila su `PickOrderTests`.

## F4, primera parte (F4a): reintentos y errores definitivos

Hecho: la feature `Features/Failures`. Un intento que falla sin que nadie lo corte publica
`AttemptFailed`; si el error es definitivo (`DiskFull`, `FileTooLarge`, `InvalidName`, `PathTooLong`, por
su código, en `Platforms/<Sistema>/`) falla ya; si no, se reintenta tras su espera
(`CopyOptions.Retries` = 2, `RetryDelays` = 1 s y 3 s) hasta agotar los intentos (`FileRetrying`). Las
esperas van por el temporizador central (`turn.After`), nunca una tarea por fichero; cancelar mientras se
espera termina al momento. Antes de reintentar, `Transfers` vuelve a mirar el origen (`LookAtSource`): si
cambió, el reintento copia la versión nueva entera, también por el lector compartido.

| Test viejo | Dónde | Estado |
|---|---|---|
| `HardeningTests.Permanent_errors_are_recognised_by_their_code` | `Features/AttemptErrorsTests` | portado |
| `HardeningTests.Cancel_while_waiting_for_a_retry_closes_the_job_at_once` | `FailureScenarios.Cancelling_while_waiting_for_a_retry_…` | portado (los dos motores) |
| `HardeningTests.Source_changed_during_copy_is_detected_and_copied_again` | `FailureScenarios.A_source_changed_mid_copy_is_copied_again_whole` | portado (los dos motores) |
| reintento y error definitivo (sin test propio) | `FailureScenarios.A_passing_error_…`, `Without_attempts_left_…`, `A_permanent_error_fails_at_once_…` | nuevo (los dos motores) |

Pendiente: origen de red caído (`NetworkTests`, F4c); mirar el
dispositivo tras un error y esperar sin gastar intentos (con F5); reintentar los fallidos a mano (con F8,
que planifica una lista fija).

## F4, segunda parte (F4b): discos colgados

Hecho: `IoGuard` pone plazo (`EngineOptions.StallTimeout`, 2 minutos por defecto) a cada operación de
disco: mirar el destino y el origen, abrir, leer, escribir, volcar, sellar y renombrar, también la copia
entera de los pequeños. Lo que no responde se abandona: el intento falla con `Stalled` y se reintenta
como cualquier error pasajero (en un parcial nuevo: cada intento tiene el suyo). La operación colgada se
sigue vigilando y, cuando por fin vuelve, suelta lo suyo: el trozo de RAM en el que aún lee o escribe (con
búferes nativos, soltarlo antes sería escribir en memoria liberada), su manejador y su parcial. Cerrar el
motor no espera a lo abandonado. Las esperas legítimas (pausa, RAM, turno) no tienen plazo.

| Test viejo | Dónde | Estado |
|---|---|---|
| `StallTests.A_write_that_never_returns_is_abandoned_and_retried` | `StallScenarios` (compartido y aislado) | portado (los dos motores) |
| `StallTests.A_small_file_copied_whole_that_never_returns_…` | `StallScenarios` | portado (los dos motores) |
| `StallTests.A_hung_target_never_holds_back_the_others` | `StallScenarios.A_hung_disk_never_holds_back_the_others` | portado (los dos motores) |
| `StallTests.A_slow_disk_that_keeps_going_and_a_long_pause_…` | `StallScenarios` (compartido y aislado) | portado (los dos motores) |
| `StallTests.Closing_the_engine_with_an_operation_that_never_returns_…` | `StallScenarios.Closing_with_…` | portado (los dos motores) |
| `StallTests.The_stall_timeout_must_be_positive` | `Features/AttemptErrorsTests` | portado |
| `StallTests.A_seal_or_rename_that_never_returns_…` | — | con los drivers (F12): el arnés no tiene un sellado que se cuelgue |

Diferencias con el motor viejo:
- Con una operación colgada, la RAM de su trozo sigue contada hasta que la operación vuelve: dice lo que
  de verdad está en uso.

## F4, tercera parte (F4c): origen de red caído

Hecho: un error de red (por código, en `Platforms/<Sistema>`) o un fichero que desaparece de golpe ya no
gasta un intento sin más. `Failures` mira si responde la raíz del volumen de origen, **una sonda por
volumen, no por fichero** (con plazo `EngineTimings.ProbeTimeout`; una sonda colgada cuenta como que no).
Si responde, el fallo no era del origen y cuenta como intento. Si no, sus ficheros esperan
(`FileRequeued` con `SourceUnavailable`) y se vuelve a mirar cada `SourceProbeEvery` por el temporizador
central; cuando vuelve, se reencolan sin gastar nada. Pasado `SourceWaitLimit` (10 minutos), la espera
cuenta como intento. Cancelar mientras espera termina al momento.

| Test viejo | Dónde | Estado |
|---|---|---|
| `NetworkTests.A_network_source_that_drops_makes_the_file_wait_…` | `NetworkSourceScenarios` | portado (los dos motores) |
| `NetworkTests` (clasificación del error de red) | `Features/AttemptErrorsTests` | portado |
| `NetworkTests` (destino de red, sonda del destino) | — | con desconectar y reconectar (F5) |
| `NetworkTests.Unbuffered_not_supported_…` | — | con los drivers (F12) |

Nuevos, en los dos motores: el origen que no vuelve falla al pasar el límite; cancelar mientras espera.
En el arnés, los tiempos del viejo (internos) se ponen por reflexión.

## F5, primera parte (F5a): desenchufar y volver por la misma ruta

Hecho: la feature `Connection` lleva si cada destino está, con **una sonda por destino, nunca una por
fichero**: una vuelta cada `EngineTimings.TargetWatchEvery` (1 s) mira si siguen ahí y si volvieron los
desconectados; tras un error de escritura, `Failures` pide una vigilancia corta del destino
(`DeviceProbeWindow`, 2 s; una aunque fallen muchos ficheros a la vez) antes de cobrar el intento.
Desconectado es una parada forzada más en la puerta de cada destino (junto a la pausa): lo que escribe se
corta y vuelve a la cola sin gastar nada (`FileRequeued` con `TargetDisconnected`), y nada empieza hasta
que vuelva. Solo vuelve con certeza (`ConnectionRules`, puro): su marca, o (sin marca nunca) ficheros de
la sesión presentes. La marca de sesión se deja antes del primer fichero (otra parada en la puerta hasta
que queda) y se queda al terminar. Registrar la raíz de un destino da el mismo si tiene su marca, o si
sigue conectado y aún no la dejó; si no, es otro dispositivo, y el de antes se da por desconectado.
Los escritores preguntan a la sonda (`IDeviceProbe`) si la raíz está. Con un error de red se mira
primero el origen (una sonda rápida) y, si responde, el destino.

| Test viejo | Dónde | Estado |
|---|---|---|
| `DisconnectTests.Unplugged_target_waits_without_spending_retries_…` | `DisconnectScenarios` | portado (los dos motores) |
| `DisconnectTests.A_write_error_that_comes_before_the_device_vanishes_…` | `DisconnectScenarios` | portado (los dos motores) |
| `DisconnectTests.A_definitive_error_is_not_retried_when_the_device_comes_back` | `DisconnectScenarios` | portado (los dos motores) |
| `DisconnectTests.An_idle_target_that_disappears_…` | `DisconnectScenarios.An_idle_target_that_goes_and_comes_back_…` | portado, sin identidad (los dos motores) |
| `DisconnectTests.Another_device_taking_the_same_path_…` | `DisconnectScenarios` | portado (los dos motores) |
| `DisconnectTests.The_marker_is_written_before_copying_…` | `DisconnectScenarios` | portado (los dos motores) |
| `SessionMarkerTests.Another_device_in_the_same_path_after_finishing_…` | `DisconnectScenarios` | portado, sin identidad (los dos motores) |
| `SessionMarkerTests.A_device_with_the_same_files_…_but_no_marker_…` | `DisconnectScenarios` | portado, sin identidad (los dos motores) |
| `SessionMarkerTests.The_same_device_coming_back_after_finishing_…` | `DisconnectScenarios.An_idle_target_…` | portado (los dos motores) |
| `SessionMarkerTests.Copying_a_device_to_another_never_copies_its_marker`, `A_marker_dropped_on_its_own_…` | `DisconnectScenarios.A_session_marker_is_never_copied` | portado (los dos motores) |
| `DisconnectTests.A_damaged_partial_from_an_earlier_attempt_…` | — | ya cubierto: cada intento tiene su propio parcial (F4b) |
| Volver en otra ruta, identidad, a mano, ambiguo; marca de otro arranque; reiniciar sesión; alias | — | F5b (abajo) |
| `DisconnectTests.A_file_that_failed_…_is_copied_again_when_the_device_comes_back`, `Failed_files_can_be_copied_again_by_hand` | — | con reintentar los fallidos (F8) |

Pruebas puras: `Features/ConnectionRulesTests` y la tabla de `PauseRulesTests` con desconectado y sin marca.
En el arnés, la desconexión se simula con una sonda (`EngineSetup.Unplugged`) en los dos motores.

## F5, segunda parte (F5b): otra ruta, identidad, a mano y sesión nueva

Hecho: quién es el dispositivo que se registra lo decide una regla pura (`TargetRules`). Su marca manda:
un destino desconectado vuelve con ella esté donde esté. Sin marca, por identidad solo vuelven destinos
desconectados que nunca la tuvieron, con todas las claves comunes iguales y ficheros suyos presentes en la
raíz nueva (lo prueba la fachada en el disco antes de preguntar: el coordinador no hace E/S); si son
varios, no se adivina (`ReconnectAmbiguous`). La marca válida de una sesión de otro arranque
(`EngineOptions.SessionMarkerValidity`, 24 h) se adopta (`SessionFound`). Al volver en otra raíz, lo
abierto y lo que aún se planifica se reubica en la nueva. Reconectar a mano retira el destino vacío que se
registró en esa raíz. Empezar de cero solo sin trabajo abierto: lo entregado se olvida y la marca se
reescribe. El alias va en mayúsculas. Los parciales que no se pudieron quitar porque el disco se fue se
quitan cuando vuelve.

| Test viejo | Dónde | Estado |
|---|---|---|
| `DisconnectTests.Same_device_coming_back_with_another_path_…` | `ReconnectScenarios` | portado (los dos motores) |
| `DisconnectTests.Without_marker_identity_needs_every_common_key_…` | `ReconnectScenarios` (con reconectar a mano) | portado (los dos motores) |
| `DisconnectTests.Without_marker_matching_identity_and_evidence_…` | `ReconnectScenarios` | portado (los dos motores) |
| `DisconnectTests.A_device_that_could_belong_to_two_sessions_…` | `ReconnectScenarios` | portado (los dos motores) |
| `SessionMarkerTests.A_valid_marker_from_another_run_…` | `ReconnectScenarios` | portado (los dos motores) |
| `SessionMarkerTests.Resetting_the_session_…` (los dos) | `ReconnectScenarios` | portado (los dos motores) |
| `AliasTests.A_target_has_no_alias_by_default_…` | `ReconnectScenarios` | portado (los dos motores) |
| `AliasTests.The_alias_survives_the_journal` | — | con el diario (F9) |
| `DeviceNameTests` | — | con el explorador (F15); borrar por el nombre que lista el disco, hecho en `AccentedNamesScenarios` |
| `RealDisconnectTests` | — | disco virtual real, solo a mano (`XPRESS_REAL_DISCONNECT=1`): se pasa en el corte (F13) |

Nuevo, en los dos motores: un parcial que se fue con el disco se quita al volver. Pruebas puras:
`Features/TargetRulesTests`.

## F6: no cabe

Hecho: entre planificar y encolar hay un paso, la feature `NoRoom`. Cada lote planificado espera a que se
mida el espacio de sus destinos (con plazo) y se corta en orden (`NoRoomRules`, puro): desde el primero que
no cabe, ese y los que lo siguen quedan en «No caben» de ese destino, sin tocar a los demás. No es un fallo:
`Ending.NoRoom`, `JobResult.NoRoom`, `WorkState.NoRoom` y un solo aviso por tirada y destino
(`FilesNoRoom`). Los lotes se admiten de uno en uno y en orden, con lo ya encolado contado contra el
espacio. Una medida solo vale si nada empezó ni acabó mientras se tomaba; con un parcial abierto, solo si
dice más. Sin saber el espacio, no se corta nada. Lo que espera vuelve a planificarse en una tirada nueva
con sus mismas rutas (`FixedToPlan`, que servirá para clonar en F8): a mano, o solo
(`TargetConfig.AutoRequeueNoRoom`) cuando cabe el primero, mirado cada `EngineTimings.FreeSpaceInterval`, al
quedar el destino sin trabajo y al volver.

| Test viejo | Dónde | Estado |
|---|---|---|
| `NoRoomTests.What_does_not_fit_…`, `What_is_already_queued_…`, `Requeue_by_hand_…`, `With_auto_requeue_off_…`, `The_list_can_be_trimmed_…`, `Without_known_free_space_everything_is_queued` | `NoRoomScenarios` | portado (los dos motores) |
| `NoRoomTests.No_room_enters_by_itself_…`, `Deleting_from_outside_…` | `NoRoomScenarios.When_free_space_grows_…` | portado (los dos motores) |
| `NoRoomTests.A_drop_is_queued_and_copied_in_natural_order` | `NoRoomScenarios` | portado (los dos motores) |
| `FreeSpaceSamplingTests.A_low_reading_while_writing_…`, `Deleting_outside_while_writing_…` | `Features/NoRoomRulesTests` | portado como cuenta pura |
| `NoRoomTests.Moving_keeps_the_source_that_did_not_fit` | — | con mover (F7) |
| `NoRoomTests.The_list_survives_the_journal` | — | con el diario (F9) |
| Borrar desde la app (`Deleting_on_the_target_…`, `Deleting_from_the_app_…`) | — | en F10 |
| `The_snapshot_says_the_free_space_left_…`, `Without_known_free_space_there_is_no_free_after`, resto de `FreeSpaceSamplingTests` | — | con la foto y el libre que se ve (F11) |
| El libre no baila mientras copia (la app vieja lo cuidaba, sin test propio) | `SnapshotScenarios.The_free_space_at_the_end_does_not_move_while_it_copies` | nuevo (los dos motores) |

Nuevos, en los dos motores: un disco lleno no corta a los demás; lo que esperaba y perdió su origen sale de
la lista. Arreglado de F5b: lo planificado para la raíz vieja de un disco que volvió en otra ocupaba la ruta
equivocada y podía haber dos copias hacia el mismo fichero (`Features/TransfersTests`).

## F7: mover

Hecho: con `CopyOptions.Move`, la feature `Move` apunta a qué destinos va cada origen y lo quita cuando
todos lo tienen y ninguna copia abierta lo va a leer (`MoveRules`, puro). Antes de quitarlo, su trabajador
comprueba en el disco que el origen no cambió y que cada destino lo tiene (tamaño y fecha), que ningún
destino es el propio origen por otro camino (un enlace, otro punto de montaje) y asegura cada destino y su
carpeta en el dispositivo; justo antes de borrar se vuelve a decidir, por si alguien empezó a leerlo. Ante
la duda se queda (`SourceKept`, con su razón). Un destino en pausa, desconectado o con el fichero fallido
hace esperar al origen; uno cancelado entero deja de contar. Las carpetas vacías se quitan hasta la tirada.
La papelera la enchufa el cliente (`EngineServices.RecycleBin`). La tirada termina (`JobRanOut` →
`MovesSettled`) cuando no queda ningún origen quitándose.

| Test viejo | Dónde | Estado |
|---|---|---|
| `MoveTests` (mover a uno y a tres, pausa, desenchufar y volver o cancelar, cancelar un fichero, otra copia abierta, origen cambiado, ya idéntico, papelera y papelera rota) | `MoveScenarios` | portado (los dos motores) |
| `NoRoomTests.Moving_keeps_the_source_that_did_not_fit` | `MoveScenarios.What_did_not_fit_…` | portado (los dos motores) |
| `Every_destination_is_secured_…`, `A_destination_that_cannot_be_secured_…` | `MoveScenarios.Every_target_is_secured_…` | portado (solo el nuevo: el gancho del viejo es interno) |
| `Moving_is_validated_when_calling_copy` | `MoveScenarios` (sin papelera) | portado; mover con espejo, en F8 |
| `Cloning_what_was_moved_fails_as_moved` (razón `SourceMoved`) | — | con clonar (F8) |
| `A_power_loss_never_removes_the_source_early_…` | — | con el diario (F9) |
| `RemoveDroppedTests` (quitar tirando y su vista previa, flujo 5) | — | con el explorador (F15): borra del destino, no del origen, y ajusta sus contadores |

Nuevos, en los dos motores: lo entregado que se borró o se estropeó antes de acabar deja el origen; mover
hacia donde ya va otra copia espera a que llegue; una carpeta con otra cosa se queda; cerrar a mitad.

Diferencia con el motor viejo: si el destino es la carpeta del origen vista por un enlace, el nuevo se queda
con el fichero (el viejo no lo comprueba).

## F8, primera parte (F8a): clonar y volver a copiar lo que falló

Hecho: `CopyEngine.CloneAsync` da a otros destinos lo que uno tiene en la sesión (lo entregado, con el origen
que guarda `Inventory`, y lo que va en camino), en sus mismas rutas y leyendo siempre del original. La feature
`Retry` guarda lo fallido de cada destino: `CopyTarget.RetryFailedAsync` lo vuelve a planificar todo; al volver
un disco desconectado, vuelve solo lo que no falló por un error definitivo. Los dos van en una tirada nueva de
ficheros con su sitio ya decidido (`FixedToPlan`), como «No caben». Lo que no se puede ni recorrer cuenta como
fallo de la tirada; si lo movió esta sesión, su razón es `SourceMoved`.

| Test viejo | Dónde | Estado |
|---|---|---|
| `PauseAllCloneTests` (los cuatro de clonar) | `CloneAndRetryScenarios` | portado (los dos motores) |
| `MoveTests.Cloning_what_was_moved_fails_as_moved` | `CloneAndRetryScenarios.Clone_reads_only_…` | portado (los dos motores) |
| `DisconnectTests.Failed_files_can_be_copied_again_by_hand`, `A_file_that_failed_…_when_the_device_comes_back` | `CloneAndRetryScenarios` | portado (los dos motores) |
| `RecopyTests` (otro contenido, idéntico desde otro origen) | `CloneAndRetryScenarios.The_same_file_thrown_again_…` | portado (los dos motores) |
| `RecopyTests` tras borrar, sus contadores y su progreso | — | en F10 y la foto (F11) |

Diferencia con el motor viejo: lo fallido vuelve en una tirada nueva con su aviso (`FailedRequeued`); en el
viejo reaparecía dentro de la tirada de antes, aunque ya hubiera terminado.

## F8, segunda parte (F8b): diferencias, espejo y sincronizar

Hecho: `CopyOptions.Mode`. El origen se recorre en estricto (lo que no se puede ver cuenta como fallo) y la
tirada espera su turno en la admisión: cuando le toca, con todo lo anterior ya contado, la feature `Sync` mueve
y borra en cada destino, y solo entonces se mide el espacio y se encola lo que falta. Qué sobra lo decide
`SyncRules`, puro, solo dentro de la carpeta que ocupa cada carpeta tirada. Un destino no se toca si el origen
no se vio entero (`SourceIncomplete`), si el alcance sería su raíz (`RootScope`) o si no está. Nunca se borra:
lo que otra copia lleva hacia allí, ocultos, ficheros del motor, enlaces (ni se siguen), lo de dentro de una
carpeta tirada, ni un nombre que solo cambia en acentos descompuestos o mayúsculas. Un disco que deja de
contestar se abandona (`StallTimeout` sin avanzar) sin frenar a los demás. La vista previa
(`CopyEngine.Preview.PlanSyncAsync`) usa las mismas reglas y no toca nada. Los modos que borran no se mezclan con mover.

| Test viejo | Dónde | Estado |
|---|---|---|
| `SyncTests` (diferencias, espejo, sincronizar, otra fecha, vista previa, raíz, ficheros propios y ocultos, origen incompleto, lo que no se puede borrar) | `SyncScenarios` | portado (los dos motores) |
| `SyncTests.Deleted_and_moved_files_go_to_the_day_history` | — | con el historial (F11) |

Nuevos, en los dos motores: lo que otra tirada lleva a esa carpeta, los contadores tras borrar y mover, y el
espacio medido después de borrar. Solo en el nuevo: cancelar antes de su turno no borra nada.

**Fallos graves del motor viejo**, encontrados aquí y arreglados en él el 21-12-2026 (`SyncTests`). Con Espejo,
Sincronizar o Diferencias borraba ficheros buenos:
- Lo que macOS lista de otra forma en exFAT y FAT (acentos descompuestos, sin el BOM inicial) parecía que
  sobraba: un «Canción.mp3» que ya estaba bien se borraba.
- Un enlace dentro de la carpeta del destino se seguía, y se borraban ficheros de fuera de ella.
- Una carpeta del origen que no se podía leer se saltaba en silencio y su copia se borraba.

Sin probar: el abandono de un disco colgado a mitad de borrar (el arnés no tiene cómo colgar un borrado).

## F9: cerrar, apagón y seguir

Hecho: con `EngineOptions.JournalPath` (o `EngineServices.Journal`) el motor guarda su sesión cuando algo
cambia, como mucho una vez por segundo y sin pasar de una décima parte del tiempo; y una última vez al cerrar,
antes de cortar nada. La recoge en un solo turno: cada feature apunta lo suyo (`Collecting`). Se escribe entera
o nada. `CopyEngine.RestoreAsync` la sigue: busca cada disco por su marca (en su ruta o en otra registrada),
devuelve lo entregado, lo fallido, lo que no cabía, el alias y lo que se movía, y encola lo que faltaba leyendo
una vez para todos. El disco que no está espera; si no está el origen, sus ficheros esperan también. Al seguir
solo se mueve lo que se movía. `CopyEngine.SessionAsync` da la sesión para guardarla con nombre.

| Test viejo | Dónde | Estado |
|---|---|---|
| `JournalTests` (los diez) | `SessionScenarios` | portado (los dos motores, cada uno con su formato) |
| `MoveTests.A_power_loss_never_removes_…` | `SessionScenarios.A_move_cut_in_the_middle_…` | portado (los dos motores) |
| `NoRoomTests.The_list_survives_the_journal`, `AliasTests.The_alias_survives_the_journal` | `SessionScenarios.Failures_no_room_and_the_alias_…` | portado (los dos motores) |
| `StressTests` | `ChaosScenarios` (12 semillas, con discos que se van y cierres a mitad) | portado (los dos motores), sin teléfonos |
| `PhoneSessionTests` | — | con los celulares (F12) |

Comprobado a mano el 21-12-2026: 20 ficheros de 60 MB a dos carpetas, el proceso muerto a mitad
(`Environment.FailFast`) y seguido desde su diario: 10 omitidos, 30 copiados, ningún parcial y todo idéntico.

**Fallos encontrados y arreglados aquí:**
- De F2, por el caos: el mismo origen a dos rutas del mismo disco colgaba la copia para siempre (dos carriles de
  un destino en la misma lectura). Regresión: `ManyDisksScenarios.The_same_file_to_two_places_…`.
- De F4b: los parciales de un apagón se quedaban en el disco para siempre (cada intento usa un nombre propio).
  Ahora se quitan la primera vez que se vuelve a escribir en su carpeta, salvo que otro los esté escribiendo.

Límites: lo tirado que aún no se terminó de recorrer al cortarse no está en el diario (igual en el viejo). Un
parcial huérfano en una carpeta en la que no se vuelve a copiar se queda. Un disco que no estaba al seguir vuelve
a recibir lo que terminó justo antes del corte sin llegar a anotarse.

## Ficheros repetidos y choques de ruta

Dos opciones de cada tirada (`CopyOptions`), solo del motor nuevo. **El mismo fichero** es el que coincide en
nombre, tamaño y fecha (con el margen de `RepeatTolerance`, 2 s; el de 100 s de `IdenticalTolerance` es solo para lo que ya está en el destino), venga del origen que venga; no se compara el
contenido. Lo que decide es dónde cae en el destino.

| Opción | Valor | Qué hace |
|---|---|---|
| `Repeats` (el mismo fichero hacia otra ruta) | `SkipAcrossDrops` (por defecto) | Si está o va por algo tirado aparte, se omite: gana el primero. Una carpeta tirada llega entera |
| | `CopyEveryPath` | Se copia en cada ruta (como el motor viejo) |
| | `SkipAlways` | Una vez por destino, también dentro de una carpeta |
| `Conflicts` (otro fichero hacia una ruta de la sesión) | `Replace` (por defecto) | Queda el último tirado, esté el anterior esperando, copiándose o ya copiado |
| | `KeepFirst` | El nuevo se omite |

- Se decide cuando le toca a la tirada, con todo lo anterior ya contado y antes de medir el espacio. Lo ya
  entregado se vuelve a mirar en el disco solo si de ello depende algo: si lo borraron, no cuenta.
- Una ruta de la sesión que perdió su fichero se repone, aunque haya otro igual en otra ruta.
- Sustituir al que se está copiando lo corta, y el nuevo entra cuando su parcial ya se quitó.
- Dos distintos hacia la misma ruta en una misma tirada: queda el primero en orden natural, siempre.
- Mover: el origen de un repetido se quita solo si la copia de la otra ruta está completa; el de un
  sustituido se queda.
- Espejo, Sincronizar, Diferencias, clonar y los reintentos no miran estas opciones.

**Diferencia con el motor viejo:** copia siempre en cada ruta y, si dos distintos chocan, el segundo se omite
si el primero aún espera y lo pisa si ya terminó: depende del momento.

Pruebas: `Features/AlreadyThereRulesTests` (sin disco, con 30.000 iguales) y `Oracle/Scenarios/RepeatScenarios`;
`ChaosScenarios` va rotando los valores según la semilla.

## Borrar nombres con acentos en exFAT desde macOS

Medido con una imagen exFAT: macOS lista «ó» como «o» + «´» y encuentra el fichero por ese nombre, pero al
borrarlo contesta que no existe, y `File.Delete` se lo calla. Solo vale el nombre con que se escribió. En FAT32
y APFS no pasa. Mover, el Espejo y la limpieza de parciales decían que lo habían quitado y seguía ahí.

- Se borra con `Platform.DeleteFile` y `DeleteEmptyFolder`: por el nombre dado y, si no borró nada y sigue ahí,
  por el compuesto. Nunca por los dos si el primero ya borró: podría haber otro que se llama igual.
- Hay nombres (`U+0958`) que no se borran por ninguno: el origen se queda y se dice (`RemoveFailed`).
- Si falta la carpeta es un error, no «ya no está»: se pudo ir el disco.
- Sincronizar reconoce por su nombre un fichero con acentos que cambió de carpeta: lo mueve, no lo copia otra vez.

Pruebas: `Oracle/Scenarios/AccentedNamesScenarios` (disco exFAT real, solo macOS, solo el motor nuevo).
**Pendiente de explicar (21-12-2026, 22:45):** tres pasadas seguidas de la batería fallaron en las tres pruebas que
leen de la imagen exFAT; las nueve siguientes, con el mismo código, pasaron. El registro de macOS no dice nada claro.
Si vuelve, el fallo ya enseña los eventos del motor.

**El motor viejo sigue con el fallo**: no pierde nada, pero dice que quitó lo que sigue ahí.

## F10: que otro toque el disco mientras se copia

El motor no sabe quién lo toca (un explorador, la app, el Finder). Tres cosas, en `CopyTarget`:

- `ChangeAsync(rutas)`: permiso para borrar, renombrar o mover algo del destino. Se niega si algo de ahí se copia o
  espera turno (o espera, con `waitForOpen`). Mientras dura, ese destino termina el fichero que escribe y no empieza
  otro; los demás siguen. Al cerrarlo, el motor mira el disco: lo que falta deja de contar y lo renombrado cuenta en
  su ruta nueva. Quien lo pide no dice qué borró.
- `RefreshAsync()`: lo mismo para lo que cambió otro programa. El motor no vigila el disco por su cuenta.
- `Structure.Within(carpeta)`: soltar dentro de una carpeta del destino.

| Regla | Dueño |
|---|---|
| Si se puede tocar una ruta | **Changes** |
| No empezar ficheros mientras tanto | **Pause** |
| Si algo «ya está», también cuando otro lo toca | **AlreadyThere**, justo antes de que el lote entre |
| Qué hay en el destino, y avisar de lo que ya no está (`DeliveredChanged`) | **Inventory** |

Ante la duda (el disco no contesta o se fue), sigue contando.

| Test viejo | Escenario |
|---|---|
| `DeleteWhileCopyingTests`, `DeleteDoesNotStallPlanningTests` | `ChangeScenarios` |
| `DeleteCancelTests` (esperar a lo cancelado) | `What_is_being_copied_cannot_be_touched_until_it_ends` |
| `RecopyTests` (borrar y volver a tirar) | `Dropped_again_while_…`, `What_another_program_deleted_…` |

**Diferencia con el motor viejo:** allí el destino se paraba a mitad del fichero mientras se borraba; aquí termina el
que escribe. **Pendiente:** el «no se cobra dos veces» de `RecopyTests` hecho en F11a.

## F11, primera parte (F11a): el historial («Hoy»)

`EngineOptions.HistoryDir`: un fichero por día, con las mismas líneas que el motor viejo. **History** solo mira hechos;
nadie depende de él. Que una ruta no se entregue (ni se cobre) dos veces lo sabe **Inventory** (`FileDelivered.IsRecopy`),
también tras seguir una sesión guardada, y sale en `FileCompleted.IsRecopy` y en el historial.

| Test viejo | Aquí |
|---|---|
| `HistoryTests` | `HistoryScenarios` (los dos motores) y `HistorySinkTests` |
| `RecopyTests`, lo de cobrar una vez | `A_path_is_delivered_once_…`, `It_is_still_delivered_once_after_a_saved_session` |

**Diferencias:** si falla el disco del historial, las líneas esperan (el viejo perdía las de ese momento). Las etiquetas
(`CopyTarget.SetLabels`) no se guardan en la sesión: el cliente las vuelve a dar.

## F11, segunda parte (F11b): la foto y la velocidad

`CopyEngine.SnapshotAsync()`: todo del mismo instante. **Progress** la pide y cada feature pone su parte (`PhotoTaken`,
como ya hacía la sesión guardada); lo que se calcula (%, lo que queda, el libre al terminar) sale de esas partes en
`TargetSnapshot`, así que no hay dos cuentas de lo mismo.

| Parte | Dueño |
|---|---|
| Lo que hay y lo que falta (`FileCounts`) | **Inventory** |
| Fallidos / libre y «no caben» | **Retry** / **NoRoom** |
| Raíz y alias / conectado / en pausa | **Targets** / **Connection** / **Pause** |
| Velocidad, tiempo trabajado, en curso, cancelados | **Progress** |

Lo escrito se cuenta aparte del coordinador (`WriteMeter`): con discos rápidos serían miles de mensajes por segundo.
Con 30.000 en cola, la foto cuesta 0,02 ms.

| Test viejo | Aquí |
|---|---|
| `SpeedTests`, `TargetSpeedTests` | `SpeedTests`, `The_average_comes_from_the_time_it_worked` |
| `ProgressAfterFailureTests` | `It_never_looks_finished_…`, `Unplugging_in_the_middle_…` (los dos motores) |
| `RecopyTests`, progreso y contadores | `Replacing_a_file_…`, `Cancelling_does_not_…` |
| `FreeSpaceSamplingTests` | `NoRoomScenarios` (ya medía así) y `The_free_space_and_what_does_not_fit` |

**Diferencia con el motor viejo:** si alguien borra por fuera lo entregado y se vuelve a tirar sin avisar al motor
(`RefreshAsync`), los hechos no bajan hasta que se copia otra vez; el % sí empieza de cero.

El progreso de una tirada (`CopyJob.ProgressAsync`) es de **Jobs**, y lo escrito a medias lo pone **Progress**:
`JobProgressScenarios`, del viejo `JobProgressTests`.

**Frases e idioma** (`TextsTests`, de `LocalizationTests`): `CopyEngine.DescribeAsync(evento)`, `Describe(error)` y
`Culture`, que se cambia mientras copia. Una prueba exige que cada evento tenga su frase en los dos idiomas.

**Disco lento** (`StallScenarios`; el viejo no lo tiene): si un destino lleva 10 s (`EngineTimings.SlowAfter`) sin contestar
a una escritura, `TargetSlow`; otro al volver a contestar. Se mide en la propia escritura, así que un origen lento no se
le achaca. Solo avisa. Los pequeños que copia el sistema de una vez no se miran: no se sabe cuál de los dos tarda.

## F11, tercera parte (F11c): los lectores

Qué hace y quién decide cada cosa: [plan-lectores.md](plan-lectores.md).

| Motor viejo | Aquí (`ReaderScenarios`, `DispatchTests`, `MatchRulesTests`) |
|---|---|
| `ReaderControlTests` (4) | los dos motores; el nuevo comprueba además los pequeños y los aislados |
| `ReaderHelpTests` (4) | los dos motores |
| `ReaderSwitchTests` (5) | los dos motores, con destinos compartidos y aislados |

**Diferencias a propósito con el viejo:**
- Un ayudante, y el disco nuevo al cambiar, tienen que coincidir también en la fecha; el viejo solo mira el tamaño.
- Al cambiar de origen mientras se mueve, el viejo borra después el fichero del disco nuevo, que nadie pidió mover.
  Aquí se quedan los dos (`SourceSwitched`).
- Un ayudante que falla no gasta intentos, y a los tres fallos seguidos se quita solo.
- Pedir más de 5 lecturas a la vez es un error; el viejo lo recorta sin decirlo.
- Pausar un origen para también lo que lee un destino aislado.

`ChaosScenarios` pausa, ayuda y cambia de origen al azar en el motor nuevo.

**Fallo encontrado al hacerlo (nuestro, no del viejo).** El reparto miraba solo las 64 primeras entradas de la cola de un
disco de origen. Con 64 o más de un destino en pausa, lleno o desconectado, los demás no copiaban nada. Ahora cada
destino tiene lo suyo en su orden (`VolumeQueue`):
`DispatchTests.A_long_queue_of_a_stopped_target_never_hides_the_work_of_another`.

## Un fichero se leía dos veces al empezar (corregido el 22-12-2026)

Antes del primer fichero se deja la marca en cada disco, y cada uno acaba cuando le toca. El primero en acabar arrancaba la
lectura solo, y los demás obligaban a leer el fichero otra vez: 586 trozos en vez de 293 y más de 3 GB en RAM con un fichero
de 2 GB a 3 discos. El viejo lo lee una vez. Las medidas de velocidad anteriores del nuevo a varios discos llevaban ese
trabajo doble, tapado por la caché del sistema: no valen. Ahora el lector espera a los que solo les falta su marca.
`ManyDisksScenarios.A_file_for_three_new_disks_is_read_once` cuenta los trozos en los dos motores.

## Poca RAM libre en el equipo

Con menos de 1 GB libre, los dos motores se paraban 100 ms en cada trozo: 700 MB a 3 discos tardaban 25 s en el viejo y
20,6 s en el nuevo. Ahora el nuevo tarda 0,6 s (22-12-2026, Mac con SSD). La reserva (`KeepFreeRam`) solo decide cuánta RAM
toma una lectura al empezar; parar a mitad queda para quien pide limitar la RAM (`LimitRam`), y sigue en cuanto se suelta
un trozo, sin dormirse. El viejo está congelado y no se ha tocado.

## 2 GB a 3 discos: medido

22-12-2026, Mac con SSD, equipo en reposo, cuatro pasadas: **1,83 s el viejo y 1,77 s el nuevo** de media. Van igual;
las diferencias de antes eran ruido. Con ficheros mezclados (2.000 de 20 KB y 20 de 40 MB a 3 discos), 5,23 s frente a 1,46 s.

## Salida de F2a: varios discos igual de rápido

`Performance/SpeedComparisonTests` (explícitos; 20-12-2026, Mac con SSD al 89 %, Debug; tres rondas
alternando quién va primero y el mejor tiempo de cada motor):

| Medida | Motor viejo | Motor nuevo |
|---|---:|---:|
| 1 fichero de 2 GB a 1 disco | 0,55 s | 0,55 s |
| 1 fichero de 2 GB a 3 discos | 1,57 s | 1,59 s |
| 5.000 ficheros de 8 KB a 1 disco | 2,66 s | 1,11 s |
| 5.000 ficheros de 8 KB a 3 discos | 13,58 s | 1,49 s |
| 2.000 × 20 KB + 20 × 40 MB a 3 discos | 3,20 s | 1,28 s |

Tres cosas medidas que el motor nuevo tuvo que hacer como el viejo (cada una costaba de 1,5× a 3× en
el fichero grande a 3 discos):
- Abrir el parcial con `FileOptions.Asynchronous` (`PartFile.Create`).
- Reutilizar los búferes de 7 MB (`BlockPool`); `ArrayPool.Shared` no guarda tantos y el recolector
  frenaba. El pool solo se vacía cuando no hay lecturas ni búferes en uso.
- Fuera de Windows, volcar cada 16 MB mientras se escribe (`PartFile.FlushEvery`).

Antes, la medida comparaba mal: el segundo motor pagaba que el disco aún vaciaba lo del primero. Por
eso ahora se alterna el orden y se toma el mejor tiempo.

## Salida de F1: copiar a un disco igual de rápido

`Performance/SpeedComparisonTests` (explícitos; 20-12-2026, Mac con SSD, Debug, segunda de dos rondas):

| Medida | Motor viejo | Motor nuevo |
|---|---:|---:|
| 1 fichero de 2 GB a un disco | 0,48 s | 0,47 s |
| 5.000 ficheros de 8 KB a un disco | 2,77 s | 1,06 s |

Dos cosas que hubo que traer del viejo para llegar ahí, porque son decisiones medidas y no detalles:
- Los pequeños (< 1 MB) no se aseguran en el disco uno a uno (`WriteRules`): con `Flush(true)` por
  fichero, los 5.000 pequeños tardaban 22,6 s (8× el viejo).
- En macOS el volcado es `fsync` y no `F_FULLFSYNC` (`Io/DiskSync`): con este, el fichero grande iba
  un 20 % más lento.

Se usó 2 GB y no 20 GB por el espacio libre del equipo; el plan pide repetirlo con 20 GB en un disco
real antes del corte (F13).

## Puerta de rendimiento de F0

`Performance/CoordinatorGateTests` (20-12-2026, Mac, Debug):

| Medida | Resultado |
|---|---:|
| Motor viejo, 3.000 ficheros de 4 KB a 3 destinos (copia real) | ~1.470 transferencias/s |
| Coordinador, ciclo de mensajes de una transferencia (empezar, terminar, 5 reacciones, observador, foto cada 5.000) desde 4 hilos | ~943.000 transferencias/s |
| Holgura | ~640× (mínimo exigido: 10×) |

Conclusión: el coordinador único no es cuello de botella; no hace falta el plan B. Dato aparte: el
motor viejo copia los pequeños bastante despacio (~490 ficheros/s por destino); es una marca a
batir en F2, no un objetivo de diseño.

## Repaso del reparto contra el motor viejo (22-12-2026)

Comparado regla por regla. Lo que el nuevo hacía distinto sin que se hubiera decidido queda como en el viejo:

| Regla | Prueba |
|---|---|
| Un aislado copia siempre por trozos y asegura cada fichero, también los pequeños | `IsolatedScenarios.It_copies_by_its_own_chunks`, `A_small_file_goes_by_chunks_too` |
| Un aislado lee por delante con su trozo (2 MB) y su RAM (200 MB): `TargetConfig.Isolated` | `IsolatedScenarios.It_reads_ahead_until_its_ram_is_full` |
| Un aislado en pausa se queda en el mismo byte | `IsolatedScenarios.Paused_it_stays_at_the_same_byte`, `Cancelled_or_closed_while_paused_…` |
| «Limitar RAM» suma todos los ficheros del disco | `MemoryScenarios.Limited_ram_is_the_limit_of_all_the_files_of_a_disk_together` |
| Lo que cambió en la cola se copia como está ahora, a la primera | `IsolatedScenarios.A_file_changed_while_it_waited_…` |
| Un disco en pausa no deja atrás los ficheros que comparte | `DispatchTests.A_stopped_target_does_not_push_back_…` |
| La RAM de proceso empieza una lectura; la extra solo se suma a la de otro | `DispatchTests.The_extra_ram_joins_a_read_…` |
| Un ayudante lee para quien copia un pequeño | `DispatchTests.A_helper_reads_for_a_target_copying_a_small_file` |
| Pequeño es hasta el límite, incluido | `OptionsTests.Defaults_match_the_design` |
| Volver a la cola no gana puesto | `DispatchTests.Going_back_to_the_queue_…` |

Diferencias que se quedan, porque ganan rendimiento: los pequeños de un disco no esperan a que el lector acabe un grande, y
al elegir se miran los 64 primeros ficheros de cada destino. En compartido manda acabar antes, no el orden; el orden solo
importa al escribir en un aislado.

## Escribir sin la caché del sistema (22-12-2026)

`TargetConfig.WriteMode` (por defecto, con caché; el cliente elige sin ella en los discos internos y de red, como hoy) y
`CopyTarget.SetWriteModeAsync`. Los pequeños van siempre con caché. El parcial de Windows nace con su tamaño final y uno
descartado se vacía antes de cerrarlo, como en el viejo.

| Test viejo | Dónde | Estado |
|---|---|---|
| `UnbufferedTests` (4) | `UnbufferedScenarios`, los dos motores | portado |
| `NetworkTests.Unbuffered_not_supported_…`, `Switching_to_unbuffered_…` | `WriteModeTests` | portado |

**Fallo del viejo:** en los Mac con chip Apple no llega a apagar la caché. `fcntl` tiene argumentos variables, que ahí van por
la pila, y se le pasan por registro: contesta que sí y el fichero queda entero en la caché (100 % medido con `mincore`; bien
llamado, 0 %). El nuevo lo hace bien (`MacCache`) y `WriteModeTests.Without_cache_nothing_stays_in_the_system_cache` lo mira.

Velocidad, 1 GB a un disco descansando 4 s entre copias (Mac con SSD, seis rondas, en segundos):

| | Viejo | Nuevo |
|---|---|---|
| Con caché | 0,58 · 0,25 · 0,28 · 0,27 · 0,22 · 0,24 | 0,43 · 0,29 · 0,26 · 0,22 · 0,24 · 0,23 |
| Sin caché | 0,29 · 0,28 · 0,30 · 0,24 · 0,22 · 0,21 | 0,24 · 0,24 · 0,25 · 0,23 · 0,21 · 0,23 |

Pendiente: probarlo en Windows.

## Qué se copia de una carpeta (22-12-2026)

El nuevo copiaba también lo oculto y lo del sistema (`.DS_Store`, `Thumbs.db`, los `._nombre` de macOS). Ahora, como el viejo,
no: `IFileFilter` (`EngineServices.Filter`), con `HiddenAndSystemFilter` de serie. Uno tirado suelto se copia siempre.

| Test viejo | Dónde | Estado |
|---|---|---|
| `ExtensibilityTests.The_default_filter_skips_hidden_files_and_folders` | `HiddenFilesScenarios`, los dos motores | portado |
| `ExtensibilityTests` (filtro del cliente) | `HiddenFilesScenarios.The_app_can_use_its_own_filter` | portado |

## Reglas del viejo que faltaban (22-12-2026)

Salieron de leer su código (planificar, escribir, vigilar, mover y errores), no de sus pruebas:

| Regla | Prueba |
|---|---|
| El plazo de una operación crece con lo que mueve: asegurar 2 GB en una memoria lenta no es estar colgada | `DiskRulesTests.The_more_there_is_to_move_…` |
| Una carpeta se crea una vez, no con cada fichero; si alguien la borra, se crea otra vez | `DiskRulesTests.A_folder_deleted_meanwhile_…` |
| Una raíz que no deja listar está: no es un disco que se fue | `DiskRulesTests.A_root_that_cannot_be_listed_is_there` |
| Un error «definitivo» de un disco que se fue no es del fichero | `OldRulesScenarios.A_final_error_from_a_disk_that_left_…` |
| Un pequeño de solo lectura se copia (en Windows, sin volver a poner la fecha) | `OldRulesScenarios.A_small_read_only_file_is_copied` |
| Todo lo tirado va en un solo orden, con los acentos en su sitio | `OldRulesScenarios.Everything_thrown_…` |

**Diferencia pedida por el usuario:** sin contestar, un disco se da por colgado a los 30 s (en el viejo, 2 minutos).

**No traído:** el viejo vigila el destino 10 s tras un error de red; el nuevo, 2 s. Lo que falle por eso vuelve a copiarse solo
cuando el destino vuelve.

## Una memoria que vuelve es la misma (22-12-2026)

Le pasó a quien probaba la app con el motor viejo: se desconectó una memoria y al volver entró como otro destino. Había tres
huecos, reproducidos en los dos motores y arreglados en los dos (`SameStickScenarios`):

- recién conectada no deja leer su marca: el viejo lo tomaba por «sin marca». Ahora se rechaza y se vuelve a intentar;
- vuelve con otra letra antes de que se note que se fue: se mira si en la de antes sigue su marca; si no, es ella;
- la marca quedó estropeada por el tirón: ahora se asegura al escribirla, y una estropeada se reconoce por sus datos y sus ficheros.

## Ningún error lo para (22-12-2026)

Con un error que no fuera de disco, el nuevo se quedaba parado: el fichero no terminaba nunca, y la vigilancia de los discos no
volvía a arrancar. Ahora falla solo ese fichero, se deja constancia y se sigue. `NeverFallsScenarios`: errores raros al leer y al
escribir (los dos motores), al mirar los discos, y en todo lo que la app puede enchufar.

## El vigilante (22-12-2026, solo el nuevo)

La red para lo que nadie previó (`Features/Watchdog`). Toda transferencia abierta avanza o tiene una razón para esperar; si en
2 minutos (o 4 veces `StallTimeout`, si es más) no pasa ninguna de las dos cosas, la suelta y vuelve a la cola sin gastar intentos.
Primero corta; si ni así contestan, da por perdido a quien la copiaba. Sale `EngineRecovered`: no debería pasar nunca, y si sale
hay algo que arreglar. `WatchdogTests` lo prueba rompiendo piezas: quien copia no contesta, el lector se pierde, una respuesta no
llega. Y que ir lento, esperar a un disco, la pausa, la cola o suspender el equipo no cuentan como atasco.

## Una pausa olvidada (22-12-2026, solo el nuevo, pedido por el usuario)

`EngineOptions.PauseLimit`: pasado ese tiempo el motor quita la pausa, sigue copiando y avisa (`PauseExpired`). De serie, sin
límite. Vale para la de un destino, la general y la de un disco de origen, cada una con su cuenta; se cambia en marcha con
`SetPauseLimit`. `PauseLimitTests`.

## Un disco colgado no estorba ni acumula (22-12-2026, solo el nuevo)

Está, pero no contesta. `HungDiskScenarios`:

- **Tres ficheros distintos seguidos** en los que se cuelga, y se deja de intentar con él: lo que le falta falla ya (`TargetHung`) y la
  tirada termina. Uno a uno serían horas. Un fichero que entre pone la cuenta a cero. Si algo de lo colgado contesta por fin
  (`LateAnswer`), o el disco vuelve, lo que falló se copia solo.
- **Un origen que no contesta** no se le achaca al destino: primero se mira el origen, como en un corte de red.
- **No contestar no es haberse ido:** gasta intento. En el viejo cuenta como desconectado, y la tirada quedaría abierta sin fin.
- **Las preguntas no se acumulan:** con la anterior sin contestar se espera a esa; si tampoco contesta, no se hace otra.
- **Recorrer lo tirado tiene plazo:** si en `StallTimeout` no aparece nada más, lo de ese disco falla y se sigue con lo demás y con las
  tiradas de detrás. Una carpeta enorme no se corta: avanza. Si quien no contesta es un destino, se sigue sin mirar qué tiene.

## El origen que se va, y otra vuelta al final (22-12-2026, pedido por el usuario; solo el nuevo)

- **Se espera sin límite** (en el viejo, 10 minutos y después fallaba todo). Con cualquier fallo se mira primero si el origen sigue ahí:
  al sacar un disco puede dar cualquier error, no solo de red. Si no está, no se le pide nada más, lo de otros orígenes sigue, y al
  volver continúa solo. Se avisa una vez (`SourceAvailability`) y se ve en la foto (`ReaderSnapshot.IsAway`).
- **Última vuelta:** lo que gastó sus intentos por algo pasajero se intenta una vez más cuando a ese destino no le queda otra cosa de la
  tirada. Con 0 intentos pedidos, no. Lo definitivo no se repite.
- `Features/Failures` se reparte: `LostSources`, `HungTargets` y `LastRound`; `FailuresFeature` solo decide de quién es la culpa.

Pruebas: `LostSourceScenarios`.

## Con trabajo, el equipo no se duerme (22-12-2026, pedido por el usuario; solo el nuevo)

`EngineOptions.KeepAwake`, de serie sí. Mientras quede una tirada abierta, sin excepciones: también en pausa y esperando a que vuelva
un disco. La pantalla sí puede apagarse. Se deja de pedir al terminar, al cerrar el motor y si el programa se cae. Windows:
`PowerSetRequest`; macOS: `IOPMAssertionCreateWithName`; Linux: `systemd-inhibit`, si está. `KeepAwakeTests` (en macOS se le pregunta al
sistema; en Windows y Linux, sin probar en un equipo real).

## Volver después de caerse (22-12-2026; solo el nuevo)

- **El proceso se mata de verdad**, una y otra vez y en momentos al azar, copiando y moviendo (`CrashTests`): al final está todo e
  idéntico, sin parciales, con la cuenta exacta, y al mover no se pierde ningún origen. Seis muertes en cada batería; a mano
  (`Killed_for_a_long_while`), 150 copiando y 150 moviendo.
- **Una sesión dañada no se lleva la copia:** al guardar, la de antes queda al lado (`.old`) y vale si la última no se puede leer. En el
  viejo se pierde.
- **Lo tirado sin recorrer también se apunta** (`SavedSession.Drops`, `UnplannedDrops`), con sus destinos, su estructura y sus opciones;
  en el viejo se pierde sin decirlo. Al volver se recorre otra vez, y lo que ya estaba o iba en camino no se repite. Por eso
  `RestoreAsync` da varias tiradas: la de lo que faltaba y una por cada cosa sin recorrer. Lo cancelado no vuelve.
- Si al volver no está el disco de algo sin recorrer, se espera a que vuelva («El disco de lo tirado no está», más abajo).

## Todo falla a la vez (22-12-2026; solo el nuevo)

`EverythingFailsTests`: seis semillas con errores raros, discos que se cuelgan, se van y vuelven, el origen que desaparece y poca RAM. La
tirada termina, lo que hay con su nombre es idéntico, no quedan parciales y la RAM vuelve a 0. Versión de horas: no se hace (decisión del
usuario, 22-12-2026).

Encontró una fuga: una lectura abandonada que volvía **con un error** no soltaba su trozo (hasta 7 MB cada vez). Arreglado en
`FileReading`; `HungDiskScenarios.A_read_that_hangs_and_then_fails_gives_its_ram_back`.

## Repaso del motor viejo: lo que faltaba (22-12-2026)

- **Lo que la app anota de un disco** (`SetLabels`) se guarda en la sesión: tras cerrar, el historial sigue con su nombre.
- **La RAM vuelve al sistema** a los 2 s de no copiar nada (`IdleRam`), como en el viejo. Medido con un fichero de
  300 MB en un disco lento: 384 → 89 MB. La nativa se pide al sistema (`IPages`: `mmap`, `VirtualAlloc`), también como el viejo: la de
  `malloc` se quedaba en 393 MB en macOS. También
  cada 5 s mientras se copia, como el viejo: la que ya se escribió y no se usa, nunca la leída sin copiar. Para el programa 2-4 ms. Sin
  pedirlo, el recolector se la queda. Y al cerrar el motor. `IdleRamTests`.
- **Reintentar solo algunos de «No caben»** (`RequeueNoRoomAsync(only)`): `Only_the_chosen_one_is_requeued`, en los dos motores.

## Parar sin cortar el fichero (22-12-2026, pedido por el usuario; solo el nuevo)

Parado, lo que se escribe espera en el mismo byte y sigue desde ahí (`TargetHold`). En el viejo, en un disco compartido, se cortaba y
empezaba de cero.

- **Parada momentánea** (borrar, renombrar o mover: `ChangeAsync`): no se corta nunca. Si pasado un segundo el lector espera por él, o hace
  falta su RAM, suelta lo leído pero su parcial sigue abierto (`KeptParts`) y se lee desde ese byte en el turno normal del lector
  (`ReadShared.From`).
- **Pausa manual:** espera igual, pero si otros necesitan su lector o su RAM, se corta y se copia entero después. Decisión del usuario.
  Si nadie más los necesita, no se corta, aunque el fichero no quepa en la RAM y el lector lo espere; se vuelve a mirar cuando llega otro.
- **Quien borra** empieza cuando acaba el trozo que se escribe; una escritura colgada no lo retiene más que `StallTimeout`.
- Con el parcial esperando se puede cancelar, cerrar, cambiar el origen o irse el disco. `HoldScenarios`, `PauseRulesTests`.

## Una sola cosa pesada por disco (22-12-2026, pedido por el usuario; solo el nuevo)

La pausa interna (`MomentaryPause`) la pide cualquier pieza que vaya a hacer algo pesado en un destino. La escritura espera en su byte y
sigue; no se ve en la foto y nunca corta un fichero. En discos mecánicos y memorias, las dos cosas a la vez van lentas las dos.

- **Al tirar:** mientras se mira qué hay ya en los destinos (y en la vista previa). Recorrer el origen va antes y no para a nadie.
- **Espejo, sincronizar y diferencias:** mientras se recorre, se mueve y se borra. **Mover:** al quitar un origen de un disco en el que
  además se copia. El viejo no para en ninguno de estos.
- Paran y siguen todos juntos, y durante un segundo el lector los espera: si no, el siguiente fichero se leería otra vez para ellos.
- Se espera un segundo como mucho a que acabe el trozo en curso; un disco colgado no la retiene. `HoldScenarios`, `MomentaryPauseTests`.

## Qué fichero lee el lector (22-12-2026, decisión del usuario; solo el nuevo)

Lo marcado como «copiar primero», la prioridad, el fichero que se puede dar **ya a más destinos**, el que no deja a ninguno para otra
lectura y el que llegó antes. En el viejo, «no deja a ninguno» va delante de «a más destinos». Mira los 64 primeros de cada destino. La
app no pone su propio orden (`IPriorityStrategy` no se trae): en compartido elige el lector. `PickRulesTests`.

## Ordenar a mano la lista de un aislado (22-12-2026, pedido por el usuario; solo el nuevo)

`CopyTarget.MoveInWorkAsync`: uno o varios ficheros que esperan, delante de otro o al final. Solo en aislados; en compartido elige el
lector y «copiar primero» sigue valiendo en los dos. Lo que llega después va detrás, y el orden se guarda con la sesión.
`ReorderScenarios`.

## Celulares y destinos con driver (22-12-2026, F12)

Un destino que no es una carpeta trae con qué hablarle (`ITargetDriver`) y el motor lo ve como un aparato más (`DriverDevice`). Las
pruebas usan, por un puente (`OldDriver`), el celular de mentira del motor viejo y el **driver MTP de verdad** sobre un teléfono
simulado que contesta como Windows. `PhoneTests` y `RealPhoneDriverTests`.

| Motor viejo | Aquí |
|---|---|
| `TargetDriverTests`, `PhoneSessionTests`, `MtpRootTests` | `PhoneTests` |
| `MtpTargetDriverTests` (lo que es de copiar) | `RealPhoneDriverTests` |
| `MtpTargetDriverTests` (explorador e índice) | con la librería del explorador (F15) |

- **Siempre aislado.** Pedirlo compartido se rechaza al añadirlo; en el viejo se podía.
- **Ocupado** (`DeviceBusy`): el fichero espera su turno, sin gastar intentos y con un solo aviso. **Dejó de atender**
  (`TargetDisconnected`): se da por desconectado, aunque el sistema aún lo vea. Las dos, como el viejo.
- **La pausa interna** espera a que acabe el fichero: con uno a medias, un celular no puede hacer otra cosa.
- **Espejo y sincronizar** funcionan si el driver sabe recorrer (`Tree`); no mueve entre carpetas: copia y borra, como el viejo.
- **Colgado:** se trata como un disco colgado (se reintenta y, si no, falla y se copia al volver). En el viejo se daba por desconectado.
- Las reglas de un driver, en `DriverContract`; las cumplen el de prueba, el MTP real sobre un teléfono simulado y el de otro equipo.
- Falta un celular de verdad en Windows.

## Discos de otro equipo (22-12-2026)

El driver que ya usa la app (`RemoteTargetDriver`) copia con el motor nuevo: dos apps de verdad hablándose por TLS, con un cable que se
corta a mitad (`NewEngineNetworkTests`, en `Host.Tests`). Compartido o aislado, espejo, y al volver la red sigue solo sin gastar intentos.

Dos arreglos en ese driver, que valen ya para la app de hoy: **si el equipo no contesta, no se sabe si el disco es uno que vuelve** (antes
entraba como nuevo y se perdía su sesión); y un corte a mitad de un fichero se dice como desconexión, no como fallo del fichero.

## El disco de lo tirado no está (22-12-2026; solo el nuevo)

Tras un reinicio, un disco externo puede montarse después de que la app se abra. En el viejo, lo tirado que no se llegó a recorrer falla
con «no existe». Aquí se espera a que vuelva, sin límite, y se recorre entonces; lo de los demás discos sigue. Vale igual para algo que se
tira. Un espejo no toca nada hasta ver el origen entero. Si el disco sí está y el fichero no, falla como siempre. `MissingSourceTests`.

- El volumen de una ruta de un disco sin montar es donde se montaría (`/Volumes/X`), no el del sistema (`UnixVolumes`).
- **La marca de sesión se deja al tirar**, no con el primer fichero en la cola: sin ella, un destino nuevo no se reconocía al volver si todo
  se caía antes de copiar nada. Lo encontró esa prueba.

## En una memoria USB de verdad (22-12-2026)

Una de 64 GB, exFAT, en macOS; orden viejo, nuevo, nuevo, viejo, contando hasta que está en el disco (`RealDiskTests`, a mano).

| | Nuevo | Viejo |
|---|---|---|
| 1.500 de 20 KB, aislado | 3,5-3,7 s | 4,1-4,7 s |
| 1.500 de 20 KB, compartido | 4,1-4,3 s | 4,3-4,5 s |
| 2 de 150 MB, aislado | 10,6 y 9,2 s | 15,3 y 9,0 s |
| 2 de 150 MB, compartido | 11,3 y 9,0 s | 17,7 y 9,2 s |

A veces una copia tarda 10-17 s en cualquiera de los dos: es la memoria. Todo quedó idéntico al origen.

## En un SSD, y un SSD con una memoria a la vez (22-12-2026)

SSD de 1 TB por USB, exFAT, en macOS. Dos vueltas de cada motor; todo idéntico al origen.

| Solo el SSD | Nuevo | Viejo |
|---|---|---|
| 1.500 de 20 KB, aislado | 2,0-2,1 s | 2,4-2,5 s |
| 1.500 de 20 KB, compartido | 2,7 s | 2,9-3,0 s |
| 6.000 de 20 KB y 20 de 150 MB, aislado | 14,6-16,4 s | 16,2-17,1 s |
| 6.000 de 20 KB y 20 de 150 MB, compartido | 18,6-19,0 s | 21,8-24,2 s |

A la vez, 1.000 de 20 KB y 8 de 150 MB: la memoria no frena al SSD en ninguno.

| | SSD, nuevo | SSD, viejo | Memoria, nuevo | Memoria, viejo |
|---|---|---|---|---|
| Aislado | 3,3 s | 3,4-3,6 s | 41,3-45,2 s | 38,7-52,4 s |
| Compartido | 3,9-4,4 s | 3,9-4,0 s | 39,6 s | 39,6-40,5 s |
