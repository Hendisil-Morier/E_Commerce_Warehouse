import React, { useState } from "react";
import { AlertTriangle, Check, RefreshCw, Sparkles } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Select } from "@/components/ui/Select";
import { aiService } from "@/services/ai.service";
import type {
  ProductAssistTone,
  SellerProductAssistResponse,
  SuggestedVariantDto,
} from "@/types/ai";
import type { UpsertVariantRequest } from "@/types/catalog";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency } from "@/utils/formatters";

export interface AiProductAssistApplyPayload {
  description?: string;
  descriptionMode: "replace" | "append" | "skip";
  variants: UpsertVariantRequest[];
}

export interface AiProductAssistModalProps {
  open: boolean;
  onClose: () => void;
  shopId: number;
  categoryId: number;
  productName: string;
  hasExistingDescription: boolean;
  existingVariantNames: string[];
  isEditMode: boolean;
  onApply: (payload: AiProductAssistApplyPayload) => Promise<void> | void;
}

const TONE_OPTIONS: Array<{ value: ProductAssistTone; label: string }> = [
  { value: "Professional", label: "Chuyên nghiệp (Chuẩn TMĐT)" },
  { value: "Friendly", label: "Thân thiện, gần gũi" },
  { value: "Concise", label: "Ngắn gọn, đi thẳng trọng tâm" },
];

export const AiProductAssistModal: React.FC<AiProductAssistModalProps> = ({
  open,
  onClose,
  shopId,
  categoryId,
  productName,
  hasExistingDescription,
  existingVariantNames,
  isEditMode,
  onApply,
}) => {
  const [keywords, setKeywords] = useState("");
  const [referencePrice, setReferencePrice] = useState("");
  const [tone, setTone] = useState<ProductAssistTone>("Professional");
  const [loading, setLoading] = useState(false);
  const [applying, setApplying] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<SellerProductAssistResponse | null>(null);
  const [descriptionMode, setDescriptionMode] = useState<"replace" | "append" | "skip">(
    hasExistingDescription ? "append" : "replace"
  );
  const [selectedSkus, setSelectedSkus] = useState<Record<string, boolean>>({});

  const handleGenerate = async (forceRegenerate = false) => {
    setError(null);
    setLoading(true);
    try {
      const parsedPrice = referencePrice.trim() ? Number(referencePrice) : null;
      const data = await aiService.generateSellerProductAssist({
        shopId,
        categoryId,
        productName,
        keywords: keywords.trim() || undefined,
        referencePrice: parsedPrice && Number.isFinite(parsedPrice) && parsedPrice > 0 ? parsedPrice : null,
        tone,
        existingVariantNames,
        forceRegenerate,
      });

      setResult(data);
      setDescriptionMode(hasExistingDescription ? "append" : "replace");

      const nextSelected: Record<string, boolean> = {};
      for (const v of data.suggestedVariants) {
        nextSelected[v.suggestedSku] = !v.isSkuConflict;
      }
      setSelectedSkus(nextSelected);
    } catch (err) {
      setError(getErrorMessage(err));
    } finally {
      setLoading(false);
    }
  };

  const toggleVariant = (sku: string) => {
    setSelectedSkus((prev) => ({ ...prev, [sku]: !prev[sku] }));
  };

  const handleConfirmApply = async () => {
    if (!result) return;
    setApplying(true);
    try {
      const chosenVariants: UpsertVariantRequest[] = result.suggestedVariants
        .filter((v) => selectedSkus[v.suggestedSku])
        .map((v: SuggestedVariantDto) => ({
          sku: v.suggestedSku,
          barcode: "",
          variantName: v.variantName,
          price: v.suggestedPrice && v.suggestedPrice > 0 ? v.suggestedPrice : 100000,
          weightGrams: v.estimatedWeightGrams ?? null,
          isActive: true,
        }));

      await onApply({
        description: result.description,
        descriptionMode,
        variants: chosenVariants,
      });
      onClose();
    } finally {
      setApplying(false);
    }
  };

  const selectedVariantCount = result
    ? result.suggestedVariants.filter((v) => selectedSkus[v.suggestedSku]).length
    : 0;

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Trợ lý AI: Viết mô tả & Gợi ý biến thể"
      size="lg"
      closeDisabled={loading || applying}
      footer={
        <>
          <Button variant="secondary" disabled={loading || applying} onClick={onClose}>
            Đóng
          </Button>
          {result && (
            <Button
              variant="secondary"
              leftIcon={<RefreshCw size={15} />}
              loading={loading}
              disabled={applying}
              onClick={() => void handleGenerate(true)}
            >
              Tạo phương án khác
            </Button>
          )}
          {result ? (
            <Button
              leftIcon={<Check size={16} />}
              loading={applying}
              disabled={loading || (descriptionMode === "skip" && selectedVariantCount === 0)}
              onClick={() => void handleConfirmApply()}
            >
              Áp dụng vào biểu mẫu
            </Button>
          ) : (
            <Button
              leftIcon={<Sparkles size={16} />}
              loading={loading}
              onClick={() => void handleGenerate(false)}
            >
              Bắt đầu tạo gợi ý
            </Button>
          )}
        </>
      }
    >
      <div style={{ display: "flex", flexDirection: "column", gap: "16px" }}>
        <div
          style={{
            padding: "12px 14px",
            borderRadius: "10px",
            background: "var(--color-bg-subtle, #f8fafc)",
            border: "1px solid var(--color-border, #e2e8f0)",
            fontSize: "0.9rem",
          }}
        >
          <strong>Sản phẩm đang soạn:</strong> {productName}
          <div style={{ color: "var(--color-muted)", fontSize: "0.82rem", marginTop: "4px" }}>
            AI chỉ tạo bản nháp gợi ý để bạn xem trước và chọn áp dụng, tuyệt đối không tự lưu vào cơ sở dữ liệu.
          </div>
        </div>

        <div className="ew-form-grid-2">
          <FormField label="Giọng văn mô tả" htmlFor="ai-tone">
            <Select
              id="ai-tone"
              value={tone}
              options={TONE_OPTIONS}
              disabled={loading}
              onChange={(e) => setTone(e.target.value as ProductAssistTone)}
            />
          </FormField>

          <FormField
            label="Giá bán tham khảo (VNĐ, tùy chọn)"
            htmlFor="ai-ref-price"
          >
            <Input
              id="ai-ref-price"
              type="number"
              min={1000}
              step={1000}
              placeholder="Ví dụ: 299000"
              value={referencePrice}
              disabled={loading}
              onChange={(e) => setReferencePrice(e.target.value)}
            />
          </FormField>
        </div>

        <FormField
          label="Đặc điểm / từ khóa nổi bật (tùy chọn)"
          htmlFor="ai-keywords"
        >
          <Input
            id="ai-keywords"
            placeholder="Ví dụ: cotton 100%, form rộng, chống thấm nước, phù hợp đi làm..."
            maxLength={300}
            value={keywords}
            disabled={loading}
            onChange={(e) => setKeywords(e.target.value)}
          />
        </FormField>

        {error && (
          <div className="ew-banner ew-banner--danger" role="alert">
            <AlertTriangle size={16} style={{ flexShrink: 0 }} />
            <span>{error}</span>
          </div>
        )}

        {result && (
          <div style={{ display: "flex", flexDirection: "column", gap: "16px", marginTop: "4px" }}>
            <div
              style={{
                border: "1px solid var(--color-border, #e2e8f0)",
                borderRadius: "10px",
                padding: "14px",
              }}
            >
              <div
                style={{
                  display: "flex",
                  justifyContent: "space-between",
                  alignItems: "center",
                  flexWrap: "wrap",
                  gap: "8px",
                  marginBottom: "10px",
                }}
              >
                <strong style={{ fontSize: "0.95rem" }}>1. Mô tả đề xuất</strong>
                <div style={{ display: "flex", gap: "10px", fontSize: "0.84rem" }}>
                  <label style={{ display: "inline-flex", alignItems: "center", gap: "4px", cursor: "pointer" }}>
                    <input
                      type="radio"
                      name="ai-desc-mode"
                      checked={descriptionMode === "replace"}
                      onChange={() => setDescriptionMode("replace")}
                    />
                    Thay thế mô tả
                  </label>
                  {hasExistingDescription && (
                    <label style={{ display: "inline-flex", alignItems: "center", gap: "4px", cursor: "pointer" }}>
                      <input
                        type="radio"
                        name="ai-desc-mode"
                        checked={descriptionMode === "append"}
                        onChange={() => setDescriptionMode("append")}
                      />
                      Chèn nối tiếp
                    </label>
                  )}
                  <label style={{ display: "inline-flex", alignItems: "center", gap: "4px", cursor: "pointer" }}>
                    <input
                      type="radio"
                      name="ai-desc-mode"
                      checked={descriptionMode === "skip"}
                      onChange={() => setDescriptionMode("skip")}
                    />
                    Không áp dụng
                  </label>
                </div>
              </div>

              {result.highlights.length > 0 && (
                <ul
                  style={{
                    margin: "0 0 10px 18px",
                    padding: 0,
                    fontSize: "0.86rem",
                    color: "var(--color-muted)",
                  }}
                >
                  {result.highlights.map((h, idx) => (
                    <li key={idx}>{h}</li>
                  ))}
                </ul>
              )}

              <div
                style={{
                  whiteSpace: "pre-wrap",
                  maxHeight: "190px",
                  overflowY: "auto",
                  padding: "10px 12px",
                  borderRadius: "8px",
                  background: "var(--color-bg-subtle, #f8fafc)",
                  fontSize: "0.88rem",
                  lineHeight: 1.55,
                }}
              >
                {result.description}
              </div>
            </div>

            <div
              style={{
                border: "1px solid var(--color-border, #e2e8f0)",
                borderRadius: "10px",
                padding: "14px",
              }}
            >
              <div style={{ marginBottom: "8px" }}>
                <strong style={{ fontSize: "0.95rem" }}>
                  2. Biến thể gợi ý ({selectedVariantCount}/{result.suggestedVariants.length} được chọn)
                </strong>
                {isEditMode && (
                  <div style={{ fontSize: "0.82rem", color: "var(--color-muted)", marginTop: "2px" }}>
                    Các biến thể được chọn sẽ được thêm trực tiếp vào sản phẩm này sau khi bạn xác nhận.
                  </div>
                )}
              </div>

              {result.suggestedVariants.length === 0 ? (
                <div style={{ fontSize: "0.86rem", color: "var(--color-muted)" }}>
                  Không có biến thể mới cần gợi ý thêm.
                </div>
              ) : (
                <div className="ew-table-wrap">
                  <table className="ew-table">
                    <thead>
                      <tr>
                        <th style={{ width: "36px" }}>Chọn</th>
                        <th>Tên biến thể</th>
                        <th>SKU gợi ý</th>
                        <th>Giá ước lượng</th>
                        <th>Khối lượng</th>
                      </tr>
                    </thead>
                    <tbody>
                      {result.suggestedVariants.map((v) => (
                        <tr key={v.suggestedSku}>
                          <td>
                            <input
                              type="checkbox"
                              checked={Boolean(selectedSkus[v.suggestedSku])}
                              onChange={() => toggleVariant(v.suggestedSku)}
                            />
                          </td>
                          <td style={{ fontWeight: 600 }}>{v.variantName}</td>
                          <td>
                            <code>{v.suggestedSku}</code>
                            {v.isSkuConflict && (
                              <div
                                style={{
                                  fontSize: "0.76rem",
                                  color: "#b45309",
                                  marginTop: "2px",
                                }}
                              >
                                SKU đã tồn tại — nên đổi sau khi thêm
                              </div>
                            )}
                          </td>
                          <td>{v.suggestedPrice ? formatCurrency(v.suggestedPrice) : "Tự nhập"}</td>
                          <td>{v.estimatedWeightGrams ? `${v.estimatedWeightGrams} g` : "—"}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>
        )}
      </div>
    </Modal>
  );
};
