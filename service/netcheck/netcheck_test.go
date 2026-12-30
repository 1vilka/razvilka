package netcheck

import "testing"

func TestParsing(t *testing.T) {
	a := parseIPWho([]byte(`{"ip":"1.2.3.4","success":true,"country":"Нидерланды","city":"Амстердам","connection":{"isp":"Host"}}`))
	if a == nil || *a != (SeenAs{"1.2.3.4", "Нидерланды, Амстердам", "Host"}) {
		t.Error(a)
	}
	if parseIPWho([]byte(`{"success":false,"ip":"1.2.3.4"}`)) != nil || parseIPWho([]byte("<html>")) != nil || parseSypex(nil) != nil {
		t.Error("принят плохой ответ")
	}
	if b := parseSypex([]byte(`{"ip":"1.2.3.4","country":{"name_ru":"Россия"},"city":null}`)); b == nil || b.Place != "Россия" {
		t.Error(b)
	}
}
