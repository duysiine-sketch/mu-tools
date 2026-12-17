
import { createClient } from "npm:@supabase/supabase-js@2";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers":
    "authorization, x-client-info, apikey, content-type, x-admin-secret",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const supabase = createClient(
  Deno.env.get("SUPABASE_URL")!,
  Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!,
);

function reply(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: { ...corsHeaders, "Content-Type": "application/json" },
  });
}

function makeKey() {
  const part = () => crypto.randomUUID().replaceAll("-", "").slice(0, 5).toUpperCase();
  return `DUY-${part()}-${part()}-${part()}`;
}

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") {
    return new Response("ok", { headers: corsHeaders });
  }

  if (req.method !== "POST") {
    return reply({ error: "Method not allowed" }, 405);
  }

  try {
    const body = await req.json();
    const action = body.action;

    // ADMIN ACTIONS
    if (action === "admin_create" || action === "admin_set_status") {
      const secret = Deno.env.get("ADMIN_SECRET");

      if (!secret || req.headers.get("x-admin-secret") !== secret) {
        return reply({ error: "Unauthorized" }, 401);
      }

      if (action === "admin_create") {
        const maxDevices = Math.max(
          1,
          Math.min(20, Number(body.max_devices) || 1),
        );

        const days = Number(body.days) || 0;
        const expiresAt = days > 0
          ? new Date(Date.now() + days * 86400000).toISOString()
          : null;

        const { data, error } = await supabase
          .from("license_keys")
          .insert({
            license_key: makeKey(),
            status: "active",
            max_devices: maxDevices,
            expires_at: expiresAt,
          })
          .select("license_key,status,max_devices,expires_at")
          .single();

        if (error) throw error;
        return reply({ success: true, license: data });
      }

      const allowed = ["active", "disabled", "revoked"];
      if (!allowed.includes(body.status)) {
        return reply({ error: "Invalid status" }, 400);
      }

      const { data, error } = await supabase
        .from("license_keys")
        .update({ status: body.status })
        .eq("license_key", body.license_key)
        .select("license_key,status")
        .single();

      if (error) throw error;
      return reply({ success: true, license: data });
    }

    // CLIENT ACTIVATION / VALIDATION
    if (action === "activate" || action === "check") {
      const licenseKey = String(body.license_key || "").trim();
      const deviceId = String(body.device_id || "").trim();
      // Optional for backward compatibility with older tool builds.
      const deviceName = String(body.device_name || "").trim().slice(0, 120);

      if (!licenseKey || !deviceId || deviceId.length > 200) {
        return reply({ valid: false, error: "Missing license_key or device_id" }, 400);
      }

      const { data: license, error } = await supabase
        .from("license_keys")
        .select("id,status,expires_at,max_devices")
        .eq("license_key", licenseKey)
        .maybeSingle();

      if (error) throw error;
      if (!license) return reply({ valid: false, error: "Key not found" });

      if (license.status !== "active") {
        return reply({ valid: false, error: license.status });
      }

      if (license.expires_at && new Date(license.expires_at).getTime() <= Date.now()) {
        return reply({ valid: false, error: "expired" });
      }

      const { data: existing, error: deviceError } = await supabase
        .from("license_devices")
        .select("id")
        .eq("license_id", license.id)
        .eq("device_id", deviceId)
        .maybeSingle();

      if (deviceError) throw deviceError;

      if (!existing && action === "check") {
        return reply({ valid: false, error: "device_not_activated" });
      }

      if (!existing) {
        const { count, error: countError } = await supabase
          .from("license_devices")
          .select("*", { count: "exact", head: true })
          .eq("license_id", license.id);

        if (countError) throw countError;

        if ((count ?? 0) >= license.max_devices) {
          return reply({ valid: false, error: "device_limit_reached" });
        }

        const { error: insertError } = await supabase
          .from("license_devices")
          .insert({
            license_id: license.id,
            device_id: deviceId,
            ...(deviceName ? { device_name: deviceName } : {}),
          });

        if (insertError) throw insertError;
      } else {
        const updateValues: Record<string, unknown> = {
          last_seen_at: new Date().toISOString(),
        };
        if (deviceName) updateValues.device_name = deviceName;

        const { error: updateError } = await supabase
          .from("license_devices")
          .update(updateValues)
          .eq("id", existing.id);

        if (updateError) throw updateError;
      }

      return reply({
        valid: true,
        status: license.status,
        expires_at: license.expires_at,
      });
    }

    return reply({ error: "Unknown action" }, 400);
  } catch (error) {
    console.error(error);
    return reply({ error: "Server error" }, 500);
  }
});
