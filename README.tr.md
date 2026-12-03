[English](README.md) | **Türkçe**

<p align="center"><img src="docs/img/banner.png" alt="Dayanak: şirket belgelerinize Türkçe sorun, kaynağıyla cevap alın" width="100%"></p>

<p align="center">
  <a href="https://github.com/cahitarslan/dayanak/actions/workflows/ci.yml"><img src="https://github.com/cahitarslan/dayanak/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/PostgreSQL-pgvector-336791" alt="PostgreSQL + pgvector">
  <img src="https://img.shields.io/badge/modeller-Ollama%20%7C%20Claude%20%7C%20OpenAI-2E8B85" alt="Ollama, Claude, OpenAI">
  <img src="https://img.shields.io/badge/lisans-MIT-E0A43A" alt="MIT">
</p>

# Dayanak

Şirket belgeleri için kendi sunucunuzda çalışan bir arama kutusu. PDF ve Word dosyalarını yüklersiniz, Türkçe sorarsınız; her cümlesi hangi parçadan geldiğini gösteren kısa bir cevap alırsınız. Cevap belgelerde yoksa tahmin yürütmez, yok der.

- **Kendi sunucunuzda çalışır.** Varsayılan yerel modelle (Ollama) hiçbir belge, soru ya da cevap makineden çıkmaz, API anahtarı gerekmez. KVKK'ya dikkat eden şirketler için asıl mesele bu.
- **İsterseniz kendi anahtarınız.** Şirket kendi Claude ya da OpenAI anahtarını ekleyip modeli soru başına seçebilir. İmajın içinde hiçbir anahtar yoktur.
- **Türkçe için yapıldı.** Kelime aramasında Türkçe büyük-küçük harf kuralları (I/ı, İ/i) ve kök kırpma, anlam aramasında çok dilli bir gömme modeli; ikisi tek sıralamada birleşir.
- **Tek komut.** `docker compose up -d` uygulamayı, PostgreSQL'i ve yerel modeli başlatır, beş örnek belgeyi yükler.

## Nasıl çalışır?

<p align="center"><img src="docs/img/how-it-works.png" alt="Etkileşimli anlatım sayfası: anlam uzayındaki parçalar, kelime ve anlam eşleşmeleri RRF ile birleşiyor" width="100%"></p>

Uygulamada aşağıdaki akışı adım adım gösteren etkileşimli bir sayfa var (`/nasil-calisir.html`, Three.js). Sayfadaki sıralama tablosu, sunucunun kullandığı birleştirme formülüyle canlı hesaplanır.

```mermaid
flowchart LR
    U[PDF / Word / metin] -->|tür, içerikten kontrol| P[Ayrıştırıcı<br/>sayfa + başlık]
    P --> C[Parçalayıcı<br/>~1000 karakter, sayfa aşmaz]
    C --> K[(PostgreSQL<br/>Türkçe terimler)]
    C --> E[Gömme modeli<br/>Ollama'da bge-m3] --> V[(pgvector)]
    Q[Soru] --> KS[Kelime araması] & VS[Anlam araması]
    K --> KS
    V --> VS
    KS & VS --> F[RRF ile birleştirme<br/>en iyi 6 parça]
    F --> L[Model: Ollama, Claude ya da OpenAI<br/>yalnızca numaralı kaynaklardan]
    L -->|akış halinde, 1 2 kaynaklarıyla| UI[Tarayıcı]
```

| Karar | Gerekçe |
|---|---|
| Kelime **ve** anlam araması, RRF ile birleşik | Kelime araması tam ifadeleri ("14 gün", madde numarası) yakalar; anlam araması eş anlamları ("izin" için "tatil"). RRF sıra numaralarını birleştirir, iki puanın birbirine benzemesi gerekmez. |
| Terimler .NET'te üretilir, Postgres'te `simple` ile indekslenir | Postgres küçük harfe çevirirken sunucu diline bakar ve Türkçe `I` harfini yanlış çevirir. Beş harflik kök kırpma, bu projeden önceki [grounded-qa deneyinden](https://github.com/cahitarslan/grounded-qa-benchmark) geliyor. |
| Bir parça iki sayfaya ya da iki bölüme yayılmaz | Kaynak gösterildiğinde sayfa ve başlık parçanın tamamı için doğru olur. |
| Arka planda indeksleme | Ekran kartı olmayan bir sunucuda uzun bir PDF'in gömülmesi dakikalar sürebilir. Asıl kayıt veritabanında; yeniden başlatmada yarım kalan belgeler kuyruğa geri girer. |
| Eşleşme yoksa model çağrılmaz | Arama boş dönerse cevap "belgelerde yok" olur; tahmin yürütebilecek bir modele hiç sorulmaz. |
| Her sağlayıcıya aynı istem | Yerel ve bulut modeller eşit şartlarda karşılaştırılır. Belge parçaları kendi etiketini kapatıp talimat gibi davranamaz. |
| Hata yerine geri çekilme | Gömme modeli çalışmıyorsa arama yalnız kelimeyle devam eder ve uyarı yazar. |

## Kurulum

```sh
git clone https://github.com/cahitarslan/dayanak && cd dayanak
cp .env.example .env        # POSTGRES_PASSWORD ve DAYANAK_ADMIN_KEY değerlerini girin
docker compose up -d        # ilk açılışta yaklaşık 4 GB model iner
# tarayıcıda http://localhost:8080
```

Kütüphane kurgusal bir şirketin beş belgesiyle açılır (personel yönetmeliği, masraf politikası, bilgi güvenliği politikası, hasar prosedürü, aydınlatma metni); ilk andan sorulacak bir şey olur. Boş başlamak için `DAYANAK_SEED_DIRECTORY=` yapın.

Kendi anahtarınızla bulut modeli kullanmak için `.env` içine `ANTHROPIC_API_KEY` ya da `OPENAI_API_KEY` girin. Arayüzde model seçici çıkar ve her soruda verinin sunucudan çıkıp çıkmadığı yazılır. Herkese açık bir kurulumda faturanın kabarmaması için `Dayanak__Limits__CloudUsdPerDay` günlük harcama tavanı koyar (modelin fiyatı `CloudInputUsdPerMTok` / `CloudOutputUsdPerMTok` ile verilir); tavan dolunca bulut soruları UTC gününün sonuna kadar reddedilir, yerel model cevap vermeye devam eder.

| Ayar (`.env`) | Varsayılan | Not |
|---|---|---|
| `OLLAMA_CHAT_MODEL` | `gemma3:4b` | Küçük işlemcide `gemma3:1b` daha hızlı, ekran kartıyla `gemma3:12b` daha iyi Türkçe yazar |
| `OLLAMA_EMBED_MODEL` | `bge-m3` | Çok dilli, 1024 boyut |
| `DAYANAK_ADMIN_KEY` | boş | Doluysa belge yükleme ve silme için gerekir. Yalnızca güvenilir ağda boş bırakın. |
| `DAYANAK_DEMO_MODE` | `false` | Herkese açık demo: yükleme kapalı, IP başına sıkı sınır |
| `DAYANAK_PUBLIC_URL` | boş | Yalnız arama motorlarının bu sunucuyu dizinlemesi isteniyorsa verilir: `sitemap.xml` ve `llms.txt` sunulur, taramaya izin verilir. Boşken sunucu aramalarda çıkmaz (`robots.txt` her şeyi kapatır, `X-Robots-Tag: noindex`). |
| `DAYANAK_EMBEDDINGS` | `Ollama` | Yalnız kelime araması için `None`, kendi anahtarınızla `OpenAI` |

Ters vekil sunucunun (reverse proxy) arkasında `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` yapın; sınırlar gerçek istemci IP'sine göre işlesin.

## API

| Yöntem | Yol | |
|---|---|---|
| `GET` | `/api/info` | Bu sunucudaki sağlayıcılar, sınırlar, demo modu |
| `GET` | `/api/documents` | İndeksleme durumuyla belge listesi |
| `POST` | `/api/documents` | Çok parçalı yükleme (`file`), tanımlıysa `X-Admin-Key` başlığı |
| `DELETE` | `/api/documents/{id}` | Belgeyi ve parçalarını siler |
| `GET` | `/api/search?q=` | Yalnızca parçalar, model yok |
| `POST` | `/api/ask` | `{ "question": "...", "provider": "Ollama" }`, cevap server-sent events olarak: `sources`, `delta`, `done` |
| `GET` | `/health` | PostgreSQL kontrolü |

## Yerel ve bulut modeli ölçmek

[`eval/`](eval/) klasöründe örnek belgelerle ilgili 46 Türkçe soru var: cevabı bilinen 36 soru ve cevabı hiçbir belgede olmayan 10 tuzak soru. Puanlama yapay zekaya bırakılmaz: gereken her bilgi, birkaç yazılış biçiminden biriyle cevapta geçmelidir. Bu yüzden bir çalıştırma yalnızca model çağrıları kadar tutar ve herkes tekrarlayabilir.

```sh
dotnet run --project eval/Dayanak.Eval -- recall                          # yalnız arama
dotnet run --project eval/Dayanak.Eval -- run --providers Ollama,Anthropic # tam karşılaştırma
```

Rapor; doğru, reddedilen ve yanlış cevapları, yakalanan tuzakları, kaynağın doğru belgeyi gösterip göstermediğini, ilk kelime ve toplam süreyi (p50/p90) ve 100 soru başına maliyeti listeler. Her cevap yanında JSON Lines olarak saklanır.

İlk sonuç: yalnız kelime araması, 36 sorunun 35'inde (%97) cevabın geçtiği parçayı ilk altıya koyuyor. Kaçırılan soru "16 yıldır çalışıyorum, kaç gün iznim var?"; belgede "15 yıl ve daha fazla" yazıyor ve burada ancak anlam araması yardımcı olabilir. Karma arama (kelime + bge-m3) 36 sorunun hepsinde buluyor.

Herkese açık demoda ölçüldü (gemma3:1b, 2 CPU çekirdeği, GPU yok, 29 Kasım 2026):

| Kurulum | Doğru | Reddetti | Yanlış | Tuzak yakalandı | Doğru belgeyi gösterdi | İlk kelime p50 | Toplam p50 |
|---|---|---|---|---|---|---|---|
| 6 parça, biçim örneği yok | %42 | %42 | %17 | %80 | %47 | 26,7 sn | 28,4 sn |
| 3 parça, tek kaynak örneği | %81 | %11 | %8 | %80 | %76 | 19,5 sn | 24,1 sn |
| aynısı, konu dışı örnek | %81 | %0 | %19 | %70 | %90 | 19,9 sn | 23,4 sn |
| **Claude Haiku 5.5, aynı 3 parça (yayındaki varsayılan)** | **%100** | %0 | %0 | **%100** | **%100** | **0,7 sn** | **0,8 sn** |

Sorun hiçbir zaman arama değildi: doğru parça her soruda modelin önündeydi. 1B'lik model altı parçada kayboluyor ve biçimi bir kez görmezse kaynak yazmıyor; parçaları üçe indirip tek örnek göstermek doğru cevapları ikiye katladı. İlk örnek cümle cevaplara sızdı; konu dışı örnek sızmıyor ama bu kez model "belgelerde yok" demeyi bırakıp tahmin etmeye başladı. 2 çekirdekte 1B model burada sınırına geliyor. Aynı arama ve aynı prompt ile Claude Haiku 5.5 46 sorunun hepsini doğru cevapladı, bütün tuzakları yakaladı ve 100 soru başına yaklaşık 1,5 cent tuttu (koşunun tamamı 54.860 giriş, 2.524 çıkış token'ı). Demo artık günlük tavanla Haiku ile cevap veriyor, yerel model seçilebilir kalıyor. Puanlama küçük ve kurgusal bir sette metin eşleştirmesi; %100'ü "burada hiç kaçırmadı" diye okuyun, garanti diye değil. İki CPU çekirdeğinde sürenin çoğu modelin soruyu okumasına gidiyor. Sıradaki ölçüm bulut modeliyle karşılaştırma.

## Geliştirme

```sh
dotnet test Dayanak.slnx    # 35 test; entegrasyon testleri Testcontainers ile PostgreSQL başlatır
python3 scripts/build-samples.py   # örnek PDF ve Word dosyalarını samples/source/ altından yeniden üretir
```

Klasörler: `src/Dayanak` (ASP.NET Core minimal API ve arayüz), `tests/Dayanak.Tests`, `eval/Dayanak.Eval`, `samples/`.

## Sınırlar

- Taranmış PDF'ler önce OCR'dan geçmeli; ayrıştırıcı yalnızca metin katmanını okur.
- Anlam araması birebir hesaplanır (yaklaşık arama indeksi yok). On binlerce parçaya kadar hızlıdır; çoğu şirket el kitabı için yeterli.
- Kurulum başına tek kütüphane. Henüz kullanıcı ya da belge bazında yetki yok; belgeler ekipten ekibe değişiyorsa şirket girişinizin arkasına koyun.
- İşlemcide çalışan küçük bir yerel model, büyük bir bulut modelinden yavaştır ve daha çok hata yapar. Deney seti tam olarak ne kadar olduğunu göstermek için var.

## Lisans

MIT. Örnek belgeler kurgusal bir şirkete aittir, hukuki danışmanlık yerine geçmez.
