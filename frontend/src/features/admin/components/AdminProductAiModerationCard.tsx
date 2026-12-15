import React, { useState } from "react";
import { AlertTriangle, CheckCircle2, ShieldAlert, Sparkles } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { aiService } from "@/services/ai.service";
import type { ProductModerationAiResult } from "@/types/ai";
import { getErrorMessage } from "@/utils/errorHandler";

export interface AdminProductAiModerationCardProps {
  productId: number;
  canReject: boolean;
  onUseRejectReason: (reason: string) => void;
}

const RISK_STYLE: Record<
  ProductModerationAiResult["riskLevel"],
  { bg: string; border: string; text: string; label: string }
> = {
  Low: {
    bg: "#ecfdf5",
    border: "#a7f3d0",
    text: "#065f46",
    label: "Rủi ro thấp — Đề xuất duyệt",
  },
  Medium: {
    bg: "#fffbeb",
    border: "#fde68a",
    text: "#92400e",
    label: "Rủi ro trung bình — Cần rà soát kỹ",
  },
  High: {
    bg: "#fef2f2",
    border: "#fecaca",
    text: "#991b1b",
    label: "Rủi ro cao — Đề xuất từ chối",
  },
};

export const AdminProductAiModerationCard: React.FC<
  AdminProductAiModerationCardProps
> = ({ productId, canReject, onUseRejectReason }) => {
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ProductModerationAiResult | null>(null);
  const [trackedProductId, setTrackedProductId] = useState<number>(productId);

  if (trackedProductId !== productId) {
    setTrackedProductId(productId);
    setResult(null);
    setError(null);
  }

  const runCheck = async (forceAiCheck = false) => {
    setError(null);
    setLoading(true);
    try {
      const data = await aiService.checkAdminProductModeration(productId, forceAiCheck);
      setResult(data);
    } catch (err) {
      setError(getErrorMessage(err));
    } finally {
      setLoading(false);
    }
  };

  const riskStyle = result ? RISK_STYLE[result.riskLevel] : null;

  return (
    <div
      style={{
        border: "1px solid var(--color-border, #e2e8f0)",
        borderRadius: "12px",
        padding: "14px 16px",
        background: "var(--color-bg-subtle, #f8fafc)",
        display: "flex",
        flexDirection: "column",
        gap: "12px",
      }}
    >
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          gap: "10px",
          flexWrap: "wrap",
        }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: "8px" }}>
          <Sparkles size={17} color="#2563eb" />
          <strong style={{ fontSize: "0.94rem" }}>Trợ lý AI sơ duyệt sản phẩm</strong>
        </div>

        <div style={{ display: "flex", gap: "8px", flexWrap: "wrap" }}>
          <Button
            size="sm"
            variant="secondary"
            leftIcon={<Sparkles size={14} />}
            loading={loading}
            onClick={() => void runCheck(false)}
          >
            {result ? "Kiểm tra lại" : "Kiểm duyệt nhanh bằng AI"}
          </Button>
          {result?.source === "RuleOnly" && (
            <Button
              size="sm"
              variant="ghost"
              disabled={loading}
              onClick={() => void runCheck(true)}
            >
              Phân tích sâu bằng AI
            </Button>
          )}
        </div>
      </div>

      {!result && !error && (
        <div style={{ fontSize: "0.83rem", color: "var(--color-muted)" }}>
          Kết hợp quy tắc tự động (0-token) và Gemini để kiểm tra tính khớp danh mục, giá bất thường, từ cấm và thông tin lách sàn. Admin luôn giữ quyết định duyệt cuối cùng.
        </div>
      )}

      {error && (
        <div className="ew-banner ew-banner--danger" role="alert">
          <AlertTriangle size={16} style={{ flexShrink: 0 }} />
          <span>{error}</span>
        </div>
      )}

      {result && riskStyle && (
        <div style={{ display: "flex", flexDirection: "column", gap: "10px" }}>
          <div
            style={{
              padding: "10px 12px",
              borderRadius: "10px",
              background: riskStyle.bg,
              border: `1px solid ${riskStyle.border}`,
              color: riskStyle.text,
              display: "flex",
              justifyContent: "space-between",
              alignItems: "center",
              flexWrap: "wrap",
              gap: "8px",
            }}
          >
            <div style={{ display: "flex", alignItems: "center", gap: "8px", fontWeight: 700, fontSize: "0.88rem" }}>
              {result.riskLevel === "Low" ? (
                <CheckCircle2 size={17} />
              ) : (
                <ShieldAlert size={17} />
              )}
              <span>{riskStyle.label}</span>
            </div>
            <div style={{ fontSize: "0.8rem", fontWeight: 600 }}>
              Điểm rủi ro: {result.riskScore}/100 ·{" "}
              {result.source === "RuleOnly"
                ? "Rule 0-token"
                : result.source === "RuleFallback"
                ? "Rule Fallback (AI tạm gián đoạn)"
                : "Rule + Gemini AI"}
              {result.fromCache ? " (Cache)" : ""}
            </div>
          </div>

          <div style={{ fontSize: "0.86rem", lineHeight: 1.5 }}>{result.summary}</div>

          {result.findings.length > 0 && (
            <ul
              style={{
                margin: 0,
                paddingLeft: "18px",
                display: "flex",
                flexDirection: "column",
                gap: "6px",
                fontSize: "0.84rem",
              }}
            >
              {result.findings.map((f, idx) => (
                <li key={`${f.code}-${idx}`}>
                  <span
                    style={{
                      fontWeight: 700,
                      color:
                        f.severity === "Critical"
                          ? "#b91c1c"
                          : f.severity === "Warning"
                          ? "#b45309"
                          : "#1d4ed8",
                    }}
                  >
                    [{f.detector} · {f.severity}]
                  </span>{" "}
                  {f.message}
                  {f.evidence && (
                    <div
                      style={{
                        fontSize: "0.79rem",
                        color: "var(--color-muted)",
                        marginTop: "2px",
                      }}
                    >
                      Bằng chứng: <code>{f.evidence}</code>
                    </div>
                  )}
                </li>
              ))}
            </ul>
          )}

          {result.suggestedRejectReason && (
            <div
              style={{
                padding: "10px 12px",
                borderRadius: "8px",
                background: "#ffffff",
                border: "1px dashed #cbd5e1",
                display: "flex",
                flexDirection: "column",
                gap: "8px",
              }}
            >
              <div style={{ fontSize: "0.82rem", fontWeight: 700, color: "#475569" }}>
                Lý do từ chối gợi ý cho người bán:
              </div>
              <div style={{ whiteSpace: "pre-wrap", fontSize: "0.83rem", color: "#334155" }}>
                {result.suggestedRejectReason}
              </div>
              {canReject && (
                <div>
                  <Button
                    size="sm"
                    variant="danger"
                    onClick={() => onUseRejectReason(result.suggestedRejectReason!)}
                  >
                    Dùng lý do này để Từ chối
                  </Button>
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </div>
  );
};
