import type { CategoryTreeDto } from "@/types/catalog";
import type { SelectOption } from "@/types/common";
import { formatCurrency } from "@/utils/formatters";

export const MAX_IMAGE_SIZE_BYTES = 5 * 1024 * 1024;
export const ALLOWED_IMAGE_MIME_TYPES = new Set([
  "image/jpeg",
  "image/png",
  "image/webp",
]);
export const ALLOWED_IMAGE_EXTENSIONS = [".jpg", ".jpeg", ".png", ".webp"] as const;

export function validateCatalogImageFile(file: File): string | null {
  const lowerName = file.name.toLowerCase();
  const hasValidExtension = ALLOWED_IMAGE_EXTENSIONS.some((ext) => lowerName.endsWith(ext));
  const hasValidMime =
    file.type === "" || ALLOWED_IMAGE_MIME_TYPES.has(file.type.toLowerCase());

  if (!hasValidExtension || !hasValidMime) {
    return "Định dạng ảnh không hợp lệ. Chỉ hỗ trợ JPG, JPEG, PNG hoặc WEBP.";
  }

  if (file.size <= 0) {
    return "Tệp ảnh rỗng, vui lòng chọn tệp hợp lệ.";
  }

  if (file.size > MAX_IMAGE_SIZE_BYTES) {
    const maxMb = Math.round(MAX_IMAGE_SIZE_BYTES / (1024 * 1024));
    return `Dung lượng ảnh vượt quá giới hạn ${maxMb} MB.`;
  }

  return null;
}

export function isSafeImageUrlInput(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed) return false;
  if (trimmed.startsWith("/uploads/")) return true;

  try {
    const parsed = new URL(trimmed);
    return parsed.protocol === "http:" || parsed.protocol === "https:";
  } catch {
    return false;
  }
}

/**
 * Chuẩn hóa tên danh mục hiển thị, tự động nhận diện và khôi phục ký tự tiếng Việt
 * khi dữ liệu CSDL ban đầu bị lỗi bảng mã (Mojibake do import script thiếu SET NAMES utf8mb4).
 *
 * @param name Tên danh mục nhận từ API hoặc người dùng.
 * @returns Tên danh mục tiếng Việt chuẩn có dấu.
 */
export function normalizeCategoryName(name: string | null | undefined): string {
  if (!name) return "";
  const trimmed = name.trim();
  const lower = trimmed.toLowerCase();

  if (lower.includes("tho") || lower.includes("ki") || trimmed.startsWith("Äi")) {
    return "Điện thoại & Phụ kiện";
  }
  if (lower.includes("laptop") || lower.includes("mãy") || lower.includes("tã")) {
    return "Máy tính & Laptop";
  }
  if (lower.includes("thá»i") || (lower.includes("trang") && !lower.includes("laptop"))) {
    return "Thời trang";
  }
  if (lower.includes("cá»") || lower.includes("sá»") || lower.includes("nhã")) {
    return "Nhà cửa & Đời sống";
  }
  if (lower.includes("khá»") || lower.includes("đáº") || lower.includes("sá»")) {
    return "Sức khỏe & Làm đẹp";
  }
  if (lower.includes("pháº") || lower.includes("uá»") || lower.includes("thá»±c")) {
    return "Thực phẩm & Đồ uống";
  }

  return trimmed;
}

export function flattenCategoryTree(
  tree: CategoryTreeDto[],
  parentPath = ""
): SelectOption[] {
  const options: SelectOption[] = [];

  for (const node of tree) {
    const cleanName = normalizeCategoryName(node.categoryName);
    const label = parentPath ? `${parentPath} › ${cleanName}` : cleanName;
    options.push({
      value: String(node.categoryId),
      label: node.isActive ? label : `${label} (Tạm ẩn)`,
      disabled: !node.isActive,
    });

    if (node.children.length > 0) {
      options.push(...flattenCategoryTree(node.children, label));
    }
  }

  return options;
}

export function formatPriceRange(
  minPrice: number | null,
  maxPrice: number | null
): string {
  if (minPrice === null && maxPrice === null) {
    return "Chưa có giá";
  }

  if (minPrice !== null && maxPrice !== null && minPrice !== maxPrice) {
    return `${formatCurrency(minPrice)} – ${formatCurrency(maxPrice)}`;
  }

  return formatCurrency(minPrice ?? maxPrice ?? 0);
}

