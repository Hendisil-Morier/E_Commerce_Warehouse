// ============================================
// AI & Smart Analytics DTOs (Phases 2 - 6)
// ============================================

// --- Pha 2: S4 Seller Product Assist ---
export type ProductAssistTone = "Professional" | "Friendly" | "Concise";

export interface SellerProductAssistRequest {
  shopId: number;
  categoryId: number;
  productName: string;
  keywords?: string;
  referencePrice?: number | null;
  tone: ProductAssistTone;
  existingVariantNames?: string[];
  forceRegenerate?: boolean;
}

export interface SuggestedVariantDto {
  variantName: string;
  suggestedSku: string;
  suggestedPrice: number | null;
  estimatedWeightGrams: number | null;
  isSkuConflict: boolean;
}

export interface SellerProductAssistResponse {
  description: string;
  highlights: string[];
  suggestedVariants: SuggestedVariantDto[];
  fromCache: boolean;
}

// --- Pha 3: A3 Admin Hybrid Product Moderation ---
export type ModerationRiskLevel = "Low" | "Medium" | "High";
export type ModerationRecommendedAction = "Approve" | "ManualReview" | "Reject";
export type ModerationSeverity = "Info" | "Warning" | "Critical";

export interface ModerationFindingDto {
  code: string;
  severity: ModerationSeverity;
  detector: "Rule" | "AI";
  message: string;
  evidence?: string | null;
}

export interface ProductModerationAiResult {
  productId: number;
  evaluatedUpdatedAt: string;
  source: "RuleOnly" | "HybridRuleAndAi";
  riskLevel: ModerationRiskLevel;
  riskScore: number;
  recommendedAction: ModerationRecommendedAction;
  summary: string;
  findings: ModerationFindingDto[];
  suggestedRejectReason: string | null;
  fromCache: boolean;
}

// --- Pha 4: Storefront Chatbot ---
export interface ChatHistoryTurn {
  role: "user" | "assistant";
  content: string;
}

export interface StorefrontChatRequest {
  message: string;
  history?: ChatHistoryTurn[];
  lastRecommendedProductIds?: number[];
}

export interface ChatProductCardDto {
  productId: number;
  productName: string;
  primaryImageUrl: string | null;
  minPrice: number | null;
  maxPrice: number | null;
  shopName: string;
  inStock: boolean;
  availableQuantity: number;
}

export interface StorefrontChatResponse {
  reply: string;
  intent: string;
  products: ChatProductCardDto[];
  quickReplies: string[];
  usedFallback: boolean;
}

// --- Pha 5: Related Products (0-Token) ---
export interface RelatedProductItemDto {
  productId: number;
  productName: string;
  shopId: number;
  shopName: string;
  categoryId: number;
  categoryName: string;
  primaryImageUrl: string | null;
  minPrice: number | null;
  maxPrice: number | null;
  inStock: boolean;
  totalAvailableQuantity: number;
  matchReason: string;
  score: number;
}

// --- Pha 6A: Stockout Forecast (0-Token) ---
export type StockoutRiskLevel = "OutOfStock" | "Critical" | "Warning" | "Safe" | "NoDemand";
export type ForecastConfidence = "High" | "Medium" | "Low";

export interface StockoutForecastItemDto {
  variantId: number;
  sku: string;
  productName: string;
  variantName: string;
  shopName: string;
  availableQuantity: number;
  soldLast7Days: number;
  soldLast30Days: number;
  dailyVelocity: number;
  daysOfSupply: number | null;
  estimatedStockoutDate: string | null;
  riskLevel: StockoutRiskLevel;
  confidence: ForecastConfidence;
  suggestedRestockQty: number;
}

export interface StockoutForecastSummaryDto {
  outOfStockCount: number;
  criticalCount: number;
  warningCount: number;
  safeCount: number;
  noDemandCount: number;
  items: StockoutForecastItemDto[];
}

// --- Pha 6B: 2D Picking Route Optimization (0-Token) ---
export interface GridPoint2D {
  x: number;
  y: number;
}

export interface PickingStopItemDto {
  issueDetailId: number;
  variantId: number;
  sku: string;
  barcode: string;
  productName: string;
  quantity: number;
  pickedQuantity: number;
}

export interface PickingRouteStopDto {
  stepOrder: number;
  locationId: number;
  locationCode: string;
  storageType: string;
  x: number;
  y: number;
  isUnmapped: boolean;
  items: PickingStopItemDto[];
}

export interface PickingRoute2DDto {
  issueId: number;
  warehouseId: number;
  gridCols: number;
  gridRows: number;
  startPoint: GridPoint2D;
  originalDistance: number;
  optimizedDistance: number;
  savedDistance: number;
  savedPercent: number;
  stops: PickingRouteStopDto[];
  pathWaypoints: GridPoint2D[];
}
