import * as signalR from "@microsoft/signalr";
import axiosClient from "@/lib/axios";
import { useAuthStore } from "@/stores/authStore";

export interface ChatConversationApiDto {
  conversationId: number;
  customerId: number;
  customerName: string;
  shopId: number;
  shopName: string;
  shopLogoUrl: string | null;
  lastMessagePreview: string | null;
  lastMessageAt: string;
  unreadCount: number;
}

export interface ChatMessageApiDto {
  messageId: number;
  conversationId: number;
  senderUserId: number;
  senderName: string;
  senderRole: "Customer" | "Seller";
  content: string;
  isRead: boolean;
  createdAt: string;
}

function resolveHubUrl(): string {
  const apiBase =
    (import.meta.env.VITE_API_BASE_URL as string | undefined)?.trim() ||
    (import.meta.env.DEV ? "http://localhost:5126" : "");
  if (apiBase) {
    return `${apiBase.replace(/\/$/, "")}/hubs/chat`;
  }
  return "/hubs/chat";
}

export const chatService = {
  async startConversation(shopId: number): Promise<ChatConversationApiDto> {
    const res = await axiosClient.post<ChatConversationApiDto>("/api/v1/chat/conversations", {
      shopId,
    });
    return res.data;
  },

  async getConversations(mode: "customer" | "seller"): Promise<ChatConversationApiDto[]> {
    const res = await axiosClient.get<ChatConversationApiDto[]>("/api/v1/chat/conversations", {
      params: { mode },
    });
    return res.data;
  },

  async getMessages(conversationId: number): Promise<ChatMessageApiDto[]> {
    const res = await axiosClient.get<ChatMessageApiDto[]>(
      `/api/v1/chat/conversations/${conversationId}/messages`
    );
    return res.data;
  },

  async sendMessage(conversationId: number, content: string): Promise<ChatMessageApiDto> {
    const res = await axiosClient.post<ChatMessageApiDto>(
      `/api/v1/chat/conversations/${conversationId}/messages`,
      { content }
    );
    return res.data;
  },

  createHubConnection(): signalR.HubConnection {
    return new signalR.HubConnectionBuilder()
      .withUrl(resolveHubUrl(), {
        accessTokenFactory: () => useAuthStore.getState().accessToken ?? "",
      })
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build();
  },
};
