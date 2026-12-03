import axiosClient from "@/lib/axios";
import type {
  BehaviorEventType,
  RecommendationSourceType,
  TrackBehaviorEventRequest,
} from "@/types/ai";

const SESSION_STORAGE_KEY = "ks_anon_session_id_v1";
const RECENT_PRODUCTS_STORAGE_KEY = "ks_recent_products_v1";
const MAX_LOCAL_RECENT_PRODUCTS = 20;

const lastTrackedViewAtByProduct = new Map<number, number>();
let lastTrackedSearch: { query: string; at: number } | null = null;
const trackedImpressions = new Set<string>();

function generateSessionId(): string {
  const randomPart =
    typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
      ? crypto.randomUUID().replace(/-/g, "")
      : `${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 12)}`;
  return `ks_${randomPart}`.slice(0, 48);
}

export function getOrCreateSessionId(): string {
  try {
    const existing = localStorage.getItem(SESSION_STORAGE_KEY);
    if (existing && /^[a-zA-Z0-9_-]{8,64}$/.test(existing)) {
      return existing;
    }
    const created = generateSessionId();
    localStorage.setItem(SESSION_STORAGE_KEY, created);
    return created;
  } catch {
    return generateSessionId();
  }
}

/**
 * Xoay vòng SessionId và xóa lịch sử xem cục bộ khi đăng xuất
 * để tài khoản khác đăng nhập trên cùng thiết bị không bị trộn lịch sử duyệt web.
 */
export function rotateSessionOnLogout(): void {
  try {
    localStorage.setItem(SESSION_STORAGE_KEY, generateSessionId());
    localStorage.removeItem(RECENT_PRODUCTS_STORAGE_KEY);
    lastTrackedViewAtByProduct.clear();
    trackedImpressions.clear();
    lastTrackedSearch = null;
  } catch {
    // Bỏ qua nếu trình duyệt chặn localStorage
  }
}

export function getLocalRecentProductIds(): number[] {
  try {
    const raw = localStorage.getItem(RECENT_PRODUCTS_STORAGE_KEY);
    if (!raw) return [];
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed)) return [];
    return parsed
      .map((v) => Number(v))
      .filter((id) => Number.isInteger(id) && id > 0)
      .slice(0, MAX_LOCAL_RECENT_PRODUCTS);
  } catch {
    return [];
  }
}

export function recordLocalRecentProduct(productId: number): number[] {
  if (!Number.isInteger(productId) || productId <= 0) {
    return getLocalRecentProductIds();
  }

  const current = getLocalRecentProductIds();
  const next = [productId, ...current.filter((id) => id !== productId)].slice(
    0,
    MAX_LOCAL_RECENT_PRODUCTS
  );

  try {
    localStorage.setItem(RECENT_PRODUCTS_STORAGE_KEY, JSON.stringify(next));
  } catch {
    // Bỏ qua nếu trình duyệt chặn localStorage
  }

  return next;
}

async function sendTrackEvent(
  eventType: BehaviorEventType,
  extra?: Partial<Omit<TrackBehaviorEventRequest, "sessionId" | "eventType">>
): Promise<void> {
  try {
    const payload: TrackBehaviorEventRequest = {
      sessionId: getOrCreateSessionId(),
      eventType,
      ...extra,
    };
    await axiosClient.post("/api/v1/events/track", payload);
  } catch {
    // Tracking không bao giờ được làm gián đoạn trải nghiệm mua sắm của người dùng
  }
}

export function trackProductView(productId: number, categoryId?: number): void {
  if (!Number.isInteger(productId) || productId <= 0) return;

  recordLocalRecentProduct(productId);

  const now = Date.now();
  const lastAt = lastTrackedViewAtByProduct.get(productId) ?? 0;
  // Chống ghi lặp khi React StrictMode mount 2 lần hoặc người dùng đổi biến thể trên cùng trang
  if (now - lastAt < 30_000) {
    return;
  }
  lastTrackedViewAtByProduct.set(productId, now);

  void sendTrackEvent("ViewProduct", {
    productId,
    categoryId: categoryId && categoryId > 0 ? categoryId : undefined,
  });
}

export function trackSearchQuery(query: string): void {
  const clean = query.trim();
  if (clean.length < 2) return;

  const now = Date.now();
  if (
    lastTrackedSearch &&
    lastTrackedSearch.query.toLowerCase() === clean.toLowerCase() &&
    now - lastTrackedSearch.at < 20_000
  ) {
    return;
  }

  lastTrackedSearch = { query: clean, at: now };
  void sendTrackEvent("Search", { searchQuery: clean.slice(0, 200) });
}

export function trackRecommendationClick(
  productId: number,
  source: RecommendationSourceType
): void {
  if (!Number.isInteger(productId) || productId <= 0) return;
  void sendTrackEvent("ClickRecommendation", {
    productId,
    recommendationSource: source,
  });
}

export function trackRecommendationImpression(
  source: RecommendationSourceType,
  productIds: number[]
): void {
  if (productIds.length === 0) return;
  const key = `${source}:${productIds.slice(0, 6).join(",")}`;
  if (trackedImpressions.has(key)) return;
  trackedImpressions.add(key);

  void sendTrackEvent("RecommendationImpression", {
    productId: productIds[0],
    recommendationSource: source,
    metadataJson: JSON.stringify({ count: productIds.length }),
  });
}

export async function mergeGuestSessionAfterLogin(): Promise<void> {
  try {
    const sessionId = getOrCreateSessionId();
    const recentProductIds = getLocalRecentProductIds();
    await axiosClient.post("/api/v1/events/merge-session", {
      sessionId,
      recentProductIds: recentProductIds.length > 0 ? recentProductIds : undefined,
    });
  } catch {
    // Không chặn luồng đăng nhập nếu đồng bộ session tạm thời lỗi
  }
}
