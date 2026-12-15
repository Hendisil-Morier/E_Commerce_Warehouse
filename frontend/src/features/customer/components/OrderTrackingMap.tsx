import React, { useEffect, useRef } from "react";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import type { OrderSellerOrderDto } from "@/types/order";
import { formatDate } from "@/utils/formatters";

interface OrderTrackingMapProps {
  sellerOrder?: OrderSellerOrderDto;
  destinationAddress: string;
}

function createPinIcon(color: string, emoji: string): L.DivIcon {
  return L.divIcon({
    className: "",
    html: `<div style="
      width: 30px;
      height: 30px;
      border-radius: 999px;
      background: ${color};
      color: #fff;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 14px;
      border: 2px solid #fff;
      box-shadow: 0 2px 8px rgba(0,0,0,0.28);
    ">${emoji}</div>`,
    iconSize: [30, 30],
    iconAnchor: [15, 15],
  });
}

export const OrderTrackingMap: React.FC<OrderTrackingMapProps> = ({
  sellerOrder,
  destinationAddress,
}) => {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<L.Map | null>(null);
  const truckMarkerRef = useRef<L.Marker | null>(null);
  const prevTruckPosRef = useRef<{ lat: number; lng: number } | null>(null);
  const traveledLineRef = useRef<L.Polyline | null>(null);
  const animFrameRef = useRef<number | null>(null);

  const whLat = sellerOrder?.warehouse?.lat != null ? Number(sellerOrder.warehouse.lat) : null;
  const whLng = sellerOrder?.warehouse?.lng != null ? Number(sellerOrder.warehouse.lng) : null;
  const destLat = sellerOrder?.destination?.lat != null ? Number(sellerOrder.destination.lat) : null;
  const destLng = sellerOrder?.destination?.lng != null ? Number(sellerOrder.destination.lng) : null;
  const estLat = sellerOrder?.estimatedPosition?.lat != null ? Number(sellerOrder.estimatedPosition.lat) : null;
  const estLng = sellerOrder?.estimatedPosition?.lng != null ? Number(sellerOrder.estimatedPosition.lng) : null;
  const progress = sellerOrder?.estimatedPosition?.progress ?? 0;

  const hasWarehouseCoords = whLat !== null && whLng !== null;
  const hasDestinationCoords = destLat !== null && destLng !== null;

  useEffect(() => {
    const el = containerRef.current;
    if (!el || !hasWarehouseCoords) return;

    if (mapRef.current) {
      mapRef.current.remove();
      mapRef.current = null;
      truckMarkerRef.current = null;
      traveledLineRef.current = null;
    }

    const map = L.map(el, {
      zoomControl: true,
      scrollWheelZoom: false,
    });
    mapRef.current = map;

    L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
      attribution: "&copy; OpenStreetMap",
    }).addTo(map);

    const escapeHtml = (value: string) =>
      value
        .replace(/&/g, "&amp;")
        .replace(/</g, "&lt;")
        .replace(/>/g, "&gt;")
        .replace(/"/g, "&quot;")
        .replace(/'/g, "&#39;");

    const whName = escapeHtml(sellerOrder?.warehouse?.name || sellerOrder?.warehouseName || "Kho xuất hàng");
    const whAddr = escapeHtml(sellerOrder?.warehouse?.address || sellerOrder?.warehouseAddress || "");
    const safeDestinationAddress = escapeHtml(destinationAddress);

    const isSameCoords =
      hasDestinationCoords &&
      whLat === destLat &&
      whLng === destLng;

    if (isSameCoords) {
      L.marker([whLat!, whLng!], {
        icon: createPinIcon("#0f766e", "📍"),
      })
        .bindPopup(
          `<strong>Kho xuất:</strong> ${whName}<br/>${whAddr}<hr style="margin:4px 0"/><strong>Điểm giao:</strong> ${safeDestinationAddress}`
        )
        .addTo(map);

      map.setView([whLat!, whLng!], 14);
      return () => {
        map.remove();
        mapRef.current = null;
      };
    }

    L.marker([whLat!, whLng!], {
      icon: createPinIcon("#0f766e", "🏭"),
    })
      .bindPopup(`<strong>Kho xuất:</strong> ${whName}<br/>${whAddr}`)
      .addTo(map);

    if (!hasDestinationCoords) {
      map.setView([whLat!, whLng!], 13);
      return () => {
        map.remove();
        mapRef.current = null;
      };
    }

    const eventPoints = (sellerOrder?.shipment?.trackingEvents ?? [])
      .slice()
      .reverse()
      .filter((ev) => ev.latitude != null && ev.longitude != null)
      .map((ev) => ({
        lat: Number(ev.latitude),
        lng: Number(ev.longitude),
        label: `${ev.title}${ev.locationName ? ` (${ev.locationName})` : ""}`,
      }));

    const fullRoute: L.LatLngExpression[] = [
      [whLat!, whLng!],
      ...eventPoints.map((p): L.LatLngExpression => [p.lat, p.lng]),
      [destLat!, destLng!],
    ];

    L.polyline(fullRoute, {
      color: "#94a3b8",
      weight: 3,
      dashArray: "6, 8",
      opacity: 0.85,
    }).addTo(map);

    eventPoints.forEach((pt) => {
      L.marker([pt.lat, pt.lng], {
        icon: createPinIcon("#0284c7", "📦"),
      })
        .bindPopup(escapeHtml(pt.label))
        .addTo(map);
    });

    L.marker([destLat!, destLng!], {
      icon: createPinIcon("#dc2626", "📍"),
    })
      .bindPopup(`<strong>Điểm giao hàng:</strong> ${safeDestinationAddress}`)
      .addTo(map);

    const initialLat = prevTruckPosRef.current?.lat ?? estLat ?? whLat!;
    const initialLng = prevTruckPosRef.current?.lng ?? estLng ?? whLng!;

    traveledLineRef.current = L.polyline(
      [
        [whLat!, whLng!],
        [initialLat, initialLng],
      ],
      {
        color: "#0f766e",
        weight: 4,
        opacity: 0.95,
      }
    ).addTo(map);

    truckMarkerRef.current = L.marker([initialLat, initialLng], {
      icon: createPinIcon("#f97316", "🚚"),
    })
      .bindPopup(`<strong>Vị trí ước tính</strong> (${Math.round(progress * 100)}% lộ trình)`)
      .addTo(map);

    map.fitBounds(L.latLngBounds(fullRoute), { padding: [36, 36], maxZoom: 13 });

    return () => {
      if (animFrameRef.current != null) {
        cancelAnimationFrame(animFrameRef.current);
      }
      map.remove();
      mapRef.current = null;
      truckMarkerRef.current = null;
      traveledLineRef.current = null;
    };
    // Khởi tạo lại map khi đổi kiện hàng hoặc đổi tọa độ gốc/đích
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sellerOrder?.sellerOrderId, whLat, whLng, destLat, destLng, destinationAddress]);

  useEffect(() => {
    if (!hasWarehouseCoords || !hasDestinationCoords || estLat === null || estLng === null) {
      return;
    }

    const marker = truckMarkerRef.current;
    const traveledLine = traveledLineRef.current;
    if (!marker || !traveledLine) return;

    const start = prevTruckPosRef.current ?? { lat: estLat, lng: estLng };
    const end = { lat: estLat, lng: estLng };

    marker.setPopupContent(
      `<strong>Vị trí ước tính</strong> (${Math.round(progress * 100)}% lộ trình)`
    );

    if (start.lat === end.lat && start.lng === end.lng) {
      marker.setLatLng([end.lat, end.lng]);
      traveledLine.setLatLngs([
        [whLat!, whLng!],
        [end.lat, end.lng],
      ]);
      prevTruckPosRef.current = end;
      return;
    }

    const durationMs = 900;
    const startTime = performance.now();

    const step = (now: number) => {
      const t = Math.min(1, (now - startTime) / durationMs);
      const eased = 1 - Math.pow(1 - t, 3);
      const curLat = start.lat + (end.lat - start.lat) * eased;
      const curLng = start.lng + (end.lng - start.lng) * eased;

      marker.setLatLng([curLat, curLng]);
      traveledLine.setLatLngs([
        [whLat!, whLng!],
        [curLat, curLng],
      ]);

      if (t < 1) {
        animFrameRef.current = requestAnimationFrame(step);
      } else {
        prevTruckPosRef.current = end;
        animFrameRef.current = null;
      }
    };

    animFrameRef.current = requestAnimationFrame(step);
    return () => {
      if (animFrameRef.current != null) {
        cancelAnimationFrame(animFrameRef.current);
      }
    };
  }, [estLat, estLng, progress, hasWarehouseCoords, hasDestinationCoords, whLat, whLng]);

  if (!hasWarehouseCoords) {
    return (
      <div
        style={{
          padding: "24px",
          borderRadius: "10px",
          border: "1px dashed var(--color-border)",
          background: "#f8fafc",
          color: "var(--color-muted)",
          fontSize: "13px",
          textAlign: "center",
        }}
      >
        Chưa có tọa độ kho xuất hàng để hiển thị bản đồ.
      </div>
    );
  }

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "8px" }}>
      <div
        ref={containerRef}
        style={{
          width: "100%",
          height: "280px",
          borderRadius: "10px",
          overflow: "hidden",
          border: "1px solid var(--color-border)",
          zIndex: 1,
        }}
      />

      {!hasDestinationCoords && (
        <div
          role="status"
          style={{
            padding: "8px 12px",
            borderRadius: "8px",
            background: "#fffbeb",
            border: "1px solid #fde68a",
            color: "#92400e",
            fontSize: "12px",
          }}
        >
          Chưa có vị trí giao hàng (đơn hàng chưa gắn tọa độ điểm nhận).
        </div>
      )}

      <div
        style={{
          display: "flex",
          flexWrap: "wrap",
          justifyContent: "space-between",
          alignItems: "center",
          gap: "8px",
          fontSize: "12px",
          color: "var(--color-muted)",
        }}
      >
        <div style={{ display: "flex", flexWrap: "wrap", gap: "12px" }}>
          <span>🏭 Kho xuất</span>
          <span>🚚 Vị trí ước tính ({Math.round(progress * 100)}%)</span>
          <span>📍 Điểm giao hàng</span>
        </div>
        {sellerOrder?.estimatedDeliveryAt && (
          <span style={{ fontWeight: 600, color: "var(--color-primary)" }}>
            Dự kiến giao: {formatDate(sellerOrder.estimatedDeliveryAt)}
          </span>
        )}
      </div>
    </div>
  );
};
