import React, { useEffect, useRef, useState } from "react";
import L from "leaflet";
import "leaflet/dist/leaflet.css";
import { Crosshair, Trash2 } from "lucide-react";

interface AddressMapPickerProps {
  latitude: number | null;
  longitude: number | null;
  onChange: (lat: number | null, lng: number | null) => void;
}

const DEFAULT_CENTER: [number, number] = [21.028511, 105.804817];

export const AddressMapPicker: React.FC<AddressMapPickerProps> = ({
  latitude,
  longitude,
  onChange,
}) => {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<L.Map | null>(null);
  const markerRef = useRef<L.Marker | null>(null);
  const onChangeRef = useRef(onChange);

  useEffect(() => {
    onChangeRef.current = onChange;
  }, [onChange]);

  const [geoError, setGeoError] = useState<string | null>(null);
  const [locating, setLocating] = useState(false);

  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;

    const initialCenter: [number, number] =
      latitude !== null && longitude !== null ? [latitude, longitude] : DEFAULT_CENTER;

    const map = L.map(el, {
      center: initialCenter,
      zoom: latitude !== null && longitude !== null ? 15 : 12,
      scrollWheelZoom: false,
    });
    mapRef.current = map;

    L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
      attribution: "&copy; OpenStreetMap",
    }).addTo(map);

    const placeMarker = (lat: number, lng: number) => {
      const roundedLat = Number(lat.toFixed(6));
      const roundedLng = Number(lng.toFixed(6));
      if (!markerRef.current) {
        const icon = L.divIcon({
          className: "",
          html: `<div style="width:26px;height:26px;border-radius:999px;background:#dc2626;color:#fff;display:flex;align-items:center;justify-content:center;font-size:13px;border:2px solid #fff;box-shadow:0 2px 6px rgba(0,0,0,0.3);">📍</div>`,
          iconSize: [26, 26],
          iconAnchor: [13, 13],
        });
        markerRef.current = L.marker([roundedLat, roundedLng], {
          icon,
          draggable: true,
        }).addTo(map);
        markerRef.current.on("dragend", () => {
          const pos = markerRef.current?.getLatLng();
          if (pos) {
            onChangeRef.current(Number(pos.lat.toFixed(6)), Number(pos.lng.toFixed(6)));
          }
        });
      } else {
        markerRef.current.setLatLng([roundedLat, roundedLng]);
      }
      onChangeRef.current(roundedLat, roundedLng);
    };

    if (latitude !== null && longitude !== null) {
      placeMarker(latitude, longitude);
    }

    map.on("click", (e: L.LeafletMouseEvent) => {
      placeMarker(e.latlng.lat, e.latlng.lng);
      setGeoError(null);
    });

    window.setTimeout(() => map.invalidateSize(), 150);

    return () => {
      map.remove();
      mapRef.current = null;
      markerRef.current = null;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;

    if (latitude === null || longitude === null) {
      if (markerRef.current) {
        markerRef.current.remove();
        markerRef.current = null;
      }
      return;
    }

    if (markerRef.current) {
      markerRef.current.setLatLng([latitude, longitude]);
    } else {
      const icon = L.divIcon({
        className: "",
        html: `<div style="width:26px;height:26px;border-radius:999px;background:#dc2626;color:#fff;display:flex;align-items:center;justify-content:center;font-size:13px;border:2px solid #fff;box-shadow:0 2px 6px rgba(0,0,0,0.3);">📍</div>`,
        iconSize: [26, 26],
        iconAnchor: [13, 13],
      });
      markerRef.current = L.marker([latitude, longitude], {
        icon,
        draggable: true,
      }).addTo(map);
      markerRef.current.on("dragend", () => {
        const pos = markerRef.current?.getLatLng();
        if (pos) {
          onChangeRef.current(Number(pos.lat.toFixed(6)), Number(pos.lng.toFixed(6)));
        }
      });
    }
    map.setView([latitude, longitude], Math.max(map.getZoom(), 14));
  }, [latitude, longitude]);

  const handleUseCurrentLocation = () => {
    setGeoError(null);
    if (!navigator.geolocation) {
      setGeoError("Trình duyệt không hỗ trợ lấy vị trí hiện tại.");
      return;
    }
    setLocating(true);
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        setLocating(false);
        onChange(Number(pos.coords.latitude.toFixed(6)), Number(pos.coords.longitude.toFixed(6)));
      },
      () => {
        setLocating(false);
        setGeoError("Không thể lấy vị trí hiện tại (bạn có thể click trực tiếp lên bản đồ).");
      },
      { enableHighAccuracy: true, timeout: 8000 }
    );
  };

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "8px" }}>
      <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", flexWrap: "wrap", gap: "8px" }}>
        <span style={{ fontSize: "12px", color: "var(--color-muted)" }}>
          Click hoặc kéo ghim trên bản đồ để chọn tọa độ (tùy chọn)
        </span>
        <div style={{ display: "flex", gap: "6px" }}>
          <button
            type="button"
            onClick={handleUseCurrentLocation}
            disabled={locating}
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: "4px",
              padding: "4px 10px",
              borderRadius: "6px",
              border: "1px solid var(--color-border)",
              background: "#fff",
              fontSize: "12px",
              fontWeight: 600,
              cursor: "pointer",
            }}
          >
            <Crosshair size={13} />
            {locating ? "Đang lấy..." : "Dùng vị trí hiện tại"}
          </button>
          {latitude !== null && longitude !== null && (
            <button
              type="button"
              onClick={() => onChange(null, null)}
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "4px",
                padding: "4px 8px",
                borderRadius: "6px",
                border: "1px solid #fecaca",
                background: "#fef2f2",
                color: "#dc2626",
                fontSize: "12px",
                cursor: "pointer",
              }}
            >
              <Trash2 size={13} /> Bỏ ghim
            </button>
          )}
        </div>
      </div>

      <div
        ref={containerRef}
        style={{
          width: "100%",
          height: "200px",
          borderRadius: "8px",
          overflow: "hidden",
          border: "1px solid var(--color-border)",
          zIndex: 1,
        }}
      />

      {latitude !== null && longitude !== null && (
        <div className="ks-tabular" style={{ fontSize: "11px", color: "var(--color-muted)" }}>
          Tọa độ đã chọn: {latitude}, {longitude}
        </div>
      )}

      {geoError && (
        <div style={{ fontSize: "12px", color: "#dc2626" }}>{geoError}</div>
      )}
    </div>
  );
};
