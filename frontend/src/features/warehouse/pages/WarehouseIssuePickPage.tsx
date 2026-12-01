import React, { useEffect, useMemo, useRef, useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  AlertTriangle,
  ArrowLeft,
  Barcode,
  CheckCircle2,
  CornerDownLeft,
  PackageCheck,
  ScanLine,
} from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { WarehousePickingMap2D } from "@/features/warehouse/components/WarehousePickingMap2D";
import { aiService } from "@/services/ai.service";
import { warehouseService } from "@/services/warehouse.service";
import { getErrorMessage } from "@/utils/errorHandler";

function playBeep(type: "ok" | "err") {
  try {
    const ctx = new AudioContext();
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = type === "ok" ? "sine" : "sawtooth";
    osc.frequency.value = type === "ok" ? 880 : 240;
    gain.gain.value = 0.08;
    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start();
    osc.stop(ctx.currentTime + (type === "ok" ? 0.1 : 0.22));
  } catch {
    // Bỏ qua nếu trình duyệt chặn AudioContext
  }
}

export const WarehouseIssuePickPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const inputRef = useRef<HTMLInputElement>(null);
  const issueId = Number(id);

  const [scanValue, setScanValue] = useState("");
  const [feedback, setFeedback] = useState<{ tone: "ok" | "err"; text: string } | null>(null);
  const [useOptimizedOrder, setUseOptimizedOrder] = useState(true);

  const issueQuery = useQuery({
    queryKey: ["warehouse", "issue", issueId],
    queryFn: () => warehouseService.getIssueById(issueId),
    enabled: Number.isFinite(issueId) && issueId > 0,
  });

  // Gọi trực tiếp Backend AI 2D Picking Route Optimization (0-token)
  const routeQuery = useQuery({
    queryKey: ["warehouse", "issue-picking-route", issueId],
    queryFn: () => aiService.getPickingRoute2D(issueId),
    enabled: Number.isFinite(issueId) && issueId > 0 && Boolean(issueQuery.data),
  });

  const scanMutation = useMutation({
    mutationFn: ({ lineId, code }: { lineId: number; code: string }) =>
      warehouseService.scanIssueLine(issueId, lineId, { code, quantity: 1 }),
    onSuccess: (updated, vars) => {
      playBeep("ok");
      setFeedback({
        tone: "ok",
        text: `Đã quét thành công mã "${vars.code}" (${updated.totalPickedQuantity}/${updated.totalQuantity} SP).`,
      });
      queryClient.setQueryData(["warehouse", "issue", issueId], updated);
      queryClient.invalidateQueries({ queryKey: ["warehouse", "issue-picking-route", issueId] });
      queryClient.invalidateQueries({ queryKey: ["warehouse", "issues"] });
    },
    onError: (err) => {
      playBeep("err");
      setFeedback({ tone: "err", text: getErrorMessage(err) });
    },
  });

  const issue = issueQuery.data;
  const pickingRoute = routeQuery.data ?? null;

  const stepOrderByLocation = useMemo(() => {
    const map = new Map<number, number>();
    pickingRoute?.stops.forEach((s) => map.set(s.locationId, s.stepOrder));
    return map;
  }, [pickingRoute]);

  const displayedDetails = useMemo(() => {
    if (!issue) return [];
    if (!useOptimizedOrder || !pickingRoute) return issue.details;
    return [...issue.details].sort((a, b) => {
      const sa = stepOrderByLocation.get(a.locationId) ?? Number.MAX_SAFE_INTEGER;
      const sb = stepOrderByLocation.get(b.locationId) ?? Number.MAX_SAFE_INTEGER;
      return sa - sb;
    });
  }, [issue, useOptimizedOrder, pickingRoute, stepOrderByLocation]);

  const refocusScanner = () => {
    window.requestAnimationFrame(() => {
      inputRef.current?.focus();
    });
  };

  useEffect(() => {
    refocusScanner();
  }, [id]);

  if (issueQuery.isLoading) {
    return (
      <div className="ew-card">
        <div className="ew-card-body">
          <Skeleton lines={6} height={24} />
        </div>
      </div>
    );
  }

  if (issueQuery.isError) {
    return (
      <div className="ew-card">
        <ErrorState
          message={getErrorMessage(issueQuery.error)}
          onRetry={() => issueQuery.refetch()}
        />
      </div>
    );
  }

  if (!issue) {
    return (
      <div className="ew-card">
        <EmptyState
          icon={<Barcode size={28} />}
          title="Không tìm thấy phiếu xuất để soạn hàng"
          description="Vui lòng chọn phiếu xuất từ danh sách W6."
          action={
            <Button variant="primary" onClick={() => navigate(ROUTES.WAREHOUSE_ISSUES)}>
              Về danh sách phiếu xuất
            </Button>
          }
        />
      </div>
    );
  }

  const totalUnits = issue.totalQuantity;
  const pickedUnits = issue.totalPickedQuantity;
  const pct = totalUnits > 0 ? Math.round((pickedUnits / totalUnits) * 100) : 0;
  const allDone = totalUnits > 0 && pickedUnits >= totalUnits;
  const isPicking = issue.status === "Picking";

  const triggerScan = (code: string, explicitLineId?: number) => {
    const trimmed = code.trim();
    if (!trimmed) {
      refocusScanner();
      return;
    }

    let targetLineId = explicitLineId;
    if (!targetLineId) {
      const norm = trimmed.toLowerCase();
      const matchedLine = issue.details.find(
        (d) =>
          d.pickedQuantity < d.quantity &&
          (d.sku.toLowerCase() === norm || (d.barcode?.toLowerCase() === norm))
      );
      if (!matchedLine) {
        playBeep("err");
        setFeedback({
          tone: "err",
          text: `Không tìm thấy dòng hàng chưa đủ số lượng khớp với mã "${trimmed}".`,
        });
        setScanValue("");
        refocusScanner();
        return;
      }
      targetLineId = matchedLine.issueDetailId;
    }

    scanMutation.mutate({ lineId: targetLineId, code: trimmed });
    setScanValue("");
    refocusScanner();
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!isPicking) {
      setFeedback({
        tone: "err",
        text: `Phiếu ${issue.issueCode} đang ở trạng thái ${issue.status} — chỉ quét soạn hàng khi ở trạng thái Đang soạn (Picking).`,
      });
      return;
    }
    triggerScan(scanValue);
  };

  return (
    <section>
      <Link to={`/warehouse/issues/${issue.issueId}`} className="ew-back-link">
        <ArrowLeft size={15} aria-hidden="true" />
        <span>Quay lại Chi tiết phiếu xuất #{issue.issueCode}</span>
      </Link>

      <PageHeader
        title={`W7-Pick · Soạn hàng & Quét mã (${issue.issueCode})`}
        subtitle="Ghi nhận trực tiếp qua API MySQL và tối ưu lộ trình soạn hàng 2D (Nearest Neighbor + 2-Opt) từ Backend."
        badge={<StatusBadge status={issue.status} domain="issue" size="md" />}
        actions={
          <Button
            variant="primary"
            size="lg"
            leftIcon={<PackageCheck size={18} />}
            disabled={!allDone || (!isPicking && issue.status !== "Packed")}
            onClick={() => navigate(`/warehouse/issues/${issue.issueId}/pack`)}
          >
            Hoàn tất soạn → Đóng gói (W7-Pack)
          </Button>
        }
      />

      {!isPicking && (
        <div className="ew-notice ew-notice--warning" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">
            <AlertTriangle size={16} aria-hidden="true" />
            <span>Phiếu hiện ở trạng thái {issue.status} — Chức năng quét soạn đã tạm khóa</span>
          </div>
          <div>
            Chỉ phiếu ở trạng thái <strong>Đang soạn (Picking)</strong> mới được quét mã vạch lấy hàng. Quay lại{" "}
            <Link to={`/warehouse/issues/${issue.issueId}`} style={{ textDecoration: "underline", fontWeight: 700 }}>
              Chi tiết phiếu xuất #{issue.issueCode}
            </Link>{" "}
            để duyệt hoặc bắt đầu soạn hàng theo đúng quy trình.
          </div>
        </div>
      )}

      <div className="ew-progress-card">
        <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
          <strong style={{ color: "var(--color-dark)", fontSize: "0.95rem" }}>
            Tiến độ soạn hàng tổng thể
          </strong>
          <span className="ks-tabular" style={{ fontWeight: 800, color: allDone ? "var(--color-primary)" : "var(--color-dark)" }}>
            {pickedUnits} / {totalUnits} sản phẩm ({pct}%)
          </span>
        </div>
        <div className="ew-progress-track">
          <div className="ew-progress-fill" style={{ width: `${pct}%` }} />
        </div>
      </div>

      <form onSubmit={handleSubmit} aria-label="Ô quét mã vạch sản phẩm">
        <label
          htmlFor="w7-rugged-scanner"
          style={{ display: "block", fontWeight: 700, fontSize: "0.86rem", color: "var(--color-dark)", marginBottom: "8px" }}
        >
          Quét mã vạch (Barcode) hoặc mã SKU — Tự động giữ focus sau mỗi lần quét
        </label>
        <div className="ew-scanner-bar">
          <Barcode size={24} className="ew-scanner-prefix" aria-hidden="true" />
          <input
            ref={inputRef}
            id="w7-rugged-scanner"
            type="text"
            autoComplete="off"
            disabled={!isPicking || scanMutation.isPending}
            className="ew-scanner-input ks-tabular"
            placeholder={
              isPicking
                ? "Đưa máy quét vào hoặc gõ mã Barcode / SKU rồi nhấn Enter..."
                : "Ô quét bị khóa vì phiếu không ở trạng thái Picking..."
            }
            value={scanValue}
            onChange={(e) => setScanValue(e.target.value)}
          />
          <span className="ew-scanner-enter-hint">
            <CornerDownLeft size={14} aria-hidden="true" />
            <span>Enter</span>
          </span>
        </div>
      </form>

      {feedback && (
        <div
          role="status"
          className={`ew-notice ${feedback.tone === "ok" ? "ew-notice--success" : "ew-notice--danger"}`}
          style={{ marginBottom: "18px" }}
        >
          <div className="ew-notice__head">
            {feedback.tone === "ok" ? (
              <CheckCircle2 size={16} aria-hidden="true" />
            ) : (
              <AlertTriangle size={16} aria-hidden="true" />
            )}
            <span>{feedback.tone === "ok" ? "Quét thành công" : "Cảnh báo quét mã"}</span>
          </div>
          <div>{feedback.text}</div>
        </div>
      )}

      {/* 2D Picking Route Map from Real Backend AI API */}
      {pickingRoute && pickingRoute.stops.length > 0 && (
        <WarehousePickingMap2D
          route={pickingRoute}
          enabled={useOptimizedOrder}
          onToggleEnabled={setUseOptimizedOrder}
        />
      )}

      <div style={{ display: "flex", flexDirection: "column", gap: "12px" }}>
        {displayedDetails.map((line) => {
          const isLineDone = line.pickedQuantity >= line.quantity;
          const stepOrder = stepOrderByLocation.get(line.locationId);

          return (
            <article
              key={line.issueDetailId}
              className={`ew-pick-card ${isLineDone ? "ew-pick-card--done" : ""}`}
            >
              <div className="ew-pick-bin-box ks-tabular">
                <div className="ew-pick-bin-label">
                  {useOptimizedOrder && stepOrder ? `Bước #${stepOrder} · ` : ""}
                  Vị trí kệ
                </div>
                <div className="ew-pick-bin-coord">{line.locationCode}</div>
              </div>

              <div style={{ minWidth: 0 }}>
                <div style={{ display: "flex", alignItems: "center", gap: "10px", flexWrap: "wrap", marginBottom: "4px" }}>
                  <strong style={{ color: "var(--color-dark)", fontSize: "1rem" }}>
                    {line.productName}
                  </strong>
                  <StatusBadge
                    status={isLineDone ? "Completed" : "Picking"}
                    labelOverride={isLineDone ? "Đủ số lượng" : "Đang lấy"}
                  />
                </div>
                <div className="ks-tabular" style={{ fontSize: "0.84rem", color: "var(--color-muted)" }}>
                  SKU: <strong>{line.sku}</strong> · Barcode: <strong>{line.barcode || "—"}</strong> · Đã lấy:{" "}
                  <strong style={{ color: isLineDone ? "var(--color-primary)" : "var(--color-dark)", fontSize: "0.95rem" }}>
                    {line.pickedQuantity} / {line.quantity}
                  </strong>
                </div>
              </div>

              <div>
                {isLineDone ? (
                  <span style={{ display: "inline-flex", alignItems: "center", gap: "6px", color: "var(--color-primary)", fontWeight: 800 }}>
                    <CheckCircle2 size={20} aria-hidden="true" />
                    <span>Đã đủ</span>
                  </span>
                ) : (
                  <Button
                    variant="secondary"
                    size="lg"
                    disabled={!isPicking || scanMutation.isPending}
                    leftIcon={<ScanLine size={17} />}
                    onClick={() => triggerScan(line.barcode || line.sku, line.issueDetailId)}
                  >
                    Quét nhanh +1
                  </Button>
                )}
              </div>
            </article>
          );
        })}
      </div>
    </section>
  );
};
