// Thin fetch wrapper. In development the API uses a built-in dev user; Entra ID sign-in
// (MSAL bearer token) plugs in here once the app registration exists.
async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`/api${path}`, init)
  if (!res.ok) {
    let message = `${res.status} ${res.statusText}`
    try {
      const body = await res.json()
      if (body?.error) message = body.error
    } catch { /* not JSON */ }
    throw new Error(message)
  }
  return res.status === 204 ? (undefined as T) : res.json()
}
const json = (method: string, body: unknown): RequestInit => ({
  method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
})

async function download(path: string, fallbackName: string) {
  const res = await fetch(`/api${path}`)
  if (!res.ok) {
    let message = `${res.status} ${res.statusText}`
    try { const body = await res.json(); if (body?.error) message = body.error } catch { /* not JSON */ }
    throw new Error(message)
  }
  const name = /filename="?([^";]+)"?/.exec(res.headers.get('Content-Disposition') ?? '')?.[1] ?? fallbackName
  const url = URL.createObjectURL(await res.blob())
  const a = document.createElement('a')
  a.href = url
  a.download = name
  a.click()
  URL.revokeObjectURL(url)
}

export const api = {
  download,
  get: <T,>(path: string) => request<T>(path),
  put: <T,>(path: string, body: unknown) => request<T>(path, json('PUT', body)),
  post: <T,>(path: string, body: unknown) => request<T>(path, json('POST', body)),
  del: (path: string) => request<void>(path, { method: 'DELETE' }),
  upload: <T,>(path: string, form: FormData) => request<T>(path, { method: 'POST', body: form }),
}

export interface Me { name: string; roles: string[] }

export interface ShopRates {
  id: number; operatorRatePerHour: number; setupRatePerHour: number; programmingRatePerHour: number
  inspectionRatePerHour: number; overheadFraction: number; defaultMarkupFraction: number
  electricityCostPerKwh: number; floorSpaceCostPerSqFtYear: number; shiftHoursPerYear: number
  minimumOrderCharge: number; defaultToleranceIn: number
}

export interface Machine {
  id: number; code: string; name: string; make?: string | null; model?: string | null; type: string; axes: number
  control?: string | null; xTravelIn?: number | null; yTravelIn?: number | null; zTravelIn?: number | null
  maxSpindleRpm?: number | null; spindlePowerHp?: number | null; spindleTaper?: string | null
  maxCuttingFeedIpm?: number | null; rapidIpm?: number | null; toolCapacity?: number | null
  toolChangeSeconds?: number | null; pallets: number; probing: boolean; throughSpindleCoolant: boolean
  purchasePrice?: number | null; depreciationYears?: number | null; annualMaintenance?: number | null
  floorSpaceSqFt?: number | null; powerDrawKw?: number | null; operatorsPerMachine: number
  unattendedCapable: boolean; overrideRatePerHour?: number | null; active: boolean; notes?: string | null
}
export interface MachineRate {
  ownership: number; floorAndPower: number; labor: number; overhead: number; calculated: number
  override?: number | null; rateUsed: number; unattendedRate?: number | null
}
export interface MachineRow { machine: Machine; rate: MachineRate }

export interface Tool {
  id: number; code: string; description: string; type: string; diameterIn: number; flutes: number
  cornerRadiusIn: number; toolMaterial?: string | null; coating?: string | null
}
export interface CuttingRow {
  data: {
    id: number; toolCode: string; material: string; operation: string; featureType: string; strategy?: string | null
    sfm: number; chipLoadIn: number; axialDocIn?: number | null; radialWocIn?: number | null
  }
  toolDescription?: string | null
  calculated?: { rpm: number; feedIpm: number; mrrIn3PerMin?: number | null; rpmCapped: boolean; feedCapped: boolean } | null
}

export interface AiSetting {
  id: number; step: string; provider: string; model?: string | null; promptVersion?: string | null
  temperature: number; enabled: boolean; changedBy?: string | null; changedAtUtc: string
}
export interface AiProvider { key: string; type: string; approvedForControlledData: boolean; models: string[] }
export interface AiSettingsResponse { settings: AiSetting[]; providers: AiProvider[]; humanOnly: string }

export interface ImportResult {
  shopRatesUpdated: boolean; machinesAdded: number; machinesUpdated: number; toolsAdded: number; toolsUpdated: number
  cuttingRowsAdded: number; cuttingRowsUpdated: number; warnings: string[]
}

export const money = (v?: number | null) => (v == null ? '' : `$${v.toFixed(2)}`)

export interface Feature {
  id?: number; type: string; diameterIn?: number | null; depthIn?: number | null; volumeIn3?: number | null; areaIn2?: number | null
  count: number; tolerance?: string | null; gdtCallout?: string | null; threadCallout?: string | null; finish?: string | null
  source: string; confirmed: boolean; reviewFlag?: string | null; through?: boolean | null; direction?: string | null
}
export interface Part {
  id: number; partNumber: string; revision?: string | null; description?: string | null; material?: string | null
  stockCostEach: number; modelFile?: string | null; printFile?: string | null; features: Feature[]
  geometryEngine?: string | null; boundingXIn?: number | null; boundingYIn?: number | null; boundingZIn?: number | null
  volumeIn3?: number | null; stockRemovalIn3?: number | null; minInternalRadiusIn?: number | null; setupDirections?: string | null; shapeClass?: string | null
}
export interface JobComponent {
  id: number; partId: number; part: Part; quantityPerAssembly: number; sourcing: 'Make' | 'Buy' | 'CustomerSupplied'
  includedInQuote: boolean; exclusionReason?: string | null
}
export interface ToolPass {
  toolCode: string; operationType: string; featureType: string; strategy?: string | null
  volumeIn3?: number | null; areaIn2?: number | null; holeDepthIn?: number | null; holeCount: number; calibrationFactor: number
  id?: number; actualMinutes?: number | null
}
export interface Operation { id?: number; setupNumber: number; machineCode: string; description: string; setupMinutes: number; actualSetupMinutes?: number | null; toolPasses: ToolPass[] }
export interface Estimate {
  id: number; quantity: number; draftedBy: string; model?: string | null; version: number; approved: boolean
  draftNotes?: string | null; operations: Operation[]
  actualsRecordedAtUtc?: string | null; actualsRecordedBy?: string | null; actualQuantity?: number | null; actualsNote?: string | null
}
export interface PricedToolPass {
  sequence: number; toolCode: string; toolDescription?: string | null; operationType: string; featureType: string
  cutMinutes: number; nonCutMinutes: number; calibrationFactor: number; minutes: number
  rpm?: number | null; feedIpm?: number | null; speedCapped: boolean; warning?: string | null
}
export interface PricedOperation {
  sequence: number; machineCode: string; description: string; ratePerHour: number; setupRatePerHour: number
  setupMinutes: number; setupCost: number; runMinutesPerPart: number; runCostPerPart: number; toolPasses: PricedToolPass[]
}
export interface EstimatePrice {
  quantity: number; operations: PricedOperation[]; runMinutesPerPart: number; setupMinutes: number; totalHours: number
  runCostPerPart: number; setupCost: number; stockCostEach: number; totalCost: number; markupFraction: number
  price: number; unitPrice: number; complete: boolean; warnings: string[]
}
export interface JobSummary { id: number; name: string; customer?: string | null; quantity: number; controlledData: boolean; createdAtUtc: string; components: number }
export interface JobDetail {
  job: Omit<JobSummary, 'components'>
  components: { component: JobComponent; estimate: Estimate | null; price: EstimatePrice | null }[]
  quote: { includedComponents: number; excludedComponents: number; unpriced: number; subtotal: number; minimumAdjustment: number; totalPrice: number; totalHours: number }
}

export interface SimilarJob {
  componentId: number; jobId: number; job: string; partNumber: string; material?: string | null; shape?: string | null
  score: number; measuredScore: number; textScore?: number | null; reasons: string[]; hasActuals: boolean
  estimateId: number; version: number; quantity: number
  runMinutesPerPart: number; setupMinutes: number; unitPrice: number; fullyPriced: boolean
  actualOverPlanned?: number | null; note?: string | null
}
export interface SimilarJobs { method: string; warning?: string | null; compared: number; jobs: SimilarJob[] }
