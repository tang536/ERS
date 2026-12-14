interface BarcodeDetectorResult {
  readonly boundingBox?: DOMRectReadOnly
  readonly cornerPoints?: { x: number; y: number }[]
  readonly format: string
  readonly rawValue: string
}

interface BarcodeDetectorOptions {
  formats?: string[]
}

interface BarcodeDetectorConstructor {
  new (options?: BarcodeDetectorOptions): BarcodeDetector
  getSupportedFormats(): Promise<string[]>
}

interface BarcodeDetector {
  detect(source: CanvasImageSource | Blob): Promise<BarcodeDetectorResult[]>
}

interface Window {
  BarcodeDetector?: BarcodeDetectorConstructor
}
