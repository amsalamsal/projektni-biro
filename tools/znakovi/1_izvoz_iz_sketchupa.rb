# Jednokratni izvoz znakova (Vanjsko uređenje PRO). Pokreće se sam pri startu SketchUpa, zapiše rezultat u
# Desktop\znakovi\izvoz i obriše sam sebe. Ne mijenja izvorne fajlove znakova.
require 'json'

module SdpZnakoviIzvoz
  SRC = File.join(ENV['USERPROFILE'].to_s.tr('\\', '/'), 'OneDrive', 'Desktop', 'znakovi')
  OUT = File.join(SRC, 'izvoz')
  IN_M = 0.0254

  def self.color_of(mat)
    return nil unless mat
    c = mat.color
    [c.red, c.green, c.blue, mat.name.to_s, mat.texture ? 1 : 0]
  end

  def self.walk(ents, tr, inherited, out, depth, path)
    ents.each do |e|
      case e
      when Sketchup::Face
        mat = e.material || inherited
        bmat = e.back_material || inherited
        mesh = e.mesh(0)
        pts = (1..mesh.count_points).map { |i| p = tr * mesh.point_at(i); [(p.x * IN_M).round(5), (p.y * IN_M).round(5), (p.z * IN_M).round(5)] }
        n = e.normal.transform(tr).normalize
        mesh.polygons.each do |poly|
          idx = poly.map { |i| i.abs - 1 }
          out[:tris] << [idx.map { |i| pts[i] }, out[:mat].call(mat), out[:mat].call(bmat), [n.x.round(4), n.y.round(4), n.z.round(4)], e.layer.name, path]
        end
      when Sketchup::Group, Sketchup::ComponentInstance
        d = e.respond_to?(:definition) ? e.definition : e.entities.parent
        walk(d.entities, tr * e.transformation, e.material || inherited, out, depth + 1, path + [d.name.to_s + (e.name.to_s.empty? ? '' : "<#{e.name}>")])
      when Sketchup::Text
        p = tr * e.point
        out[:texts] << [e.text.to_s, (p.x * IN_M).round(3), (p.y * IN_M).round(3), (p.z * IN_M).round(3)]
      end
    end
  end

  def self.run
    Dir.mkdir(OUT) unless File.directory?(OUT)
    model = Sketchup.active_model
    log = []
    Dir.glob(File.join(SRC, '*.skp')).sort.each do |file|
      base = File.basename(file, '.skp')
      begin
        defn = model.definitions.load(file)
        mats = {}
        mat_list = []
        matf = lambda do |m|
          k = color_of(m)
          next -1 unless k
          mats[k] ||= (mat_list << k; mat_list.length - 1)
        end
        signs = []
        others = { tris: [], texts: [], mat: matf }
        top = defn.entities.to_a
        top.each_with_index do |e, i|
          if e.is_a?(Sketchup::Group) || e.is_a?(Sketchup::ComponentInstance)
            d = e.respond_to?(:definition) ? e.definition : e.entities.parent
            out = { tris: [], texts: [], mat: matf }
            walk(d.entities, e.transformation, e.material, out, 1, [d.name.to_s])
            bb = e.bounds
            skp = nil
            if e.is_a?(Sketchup::ComponentInstance)
              skp = File.join(OUT, "#{base}_#{i}.skp")
              begin
                d.save_as(skp)
              rescue StandardError => ex
                log << "save_as #{base} #{i}: #{ex.message}"
                skp = nil
              end
            end
            signs << { index: i, kind: e.class.name, defn: d.name.to_s, name: e.name.to_s, layer: e.layer.name,
                       material: color_of(e.material),
                       origin: e.transformation.origin.to_a.map { |v| (v * IN_M).round(4) },
                       axes: [e.transformation.xaxis.to_a, e.transformation.yaxis.to_a, e.transformation.zaxis.to_a].map { |a| a.map { |v| v.round(4) } },
                       bbox: [bb.min.to_a, bb.max.to_a].map { |p| p.map { |v| (v * IN_M).round(4) } },
                       skp: skp && File.basename(skp), tris: out[:tris], texts: out[:texts],
                       description: d.description.to_s, attrs: (d.attribute_dictionaries || []).map(&:name) }
          else
            walk([e], Geom::Transformation.new, nil, others, 0, ['(top)'])
          end
        end
        File.write(File.join(OUT, "#{base}.json"), JSON.generate(file: base, materials: mat_list, signs: signs, loose_tris: others[:tris].length, texts: others[:texts],
                                                                  layers: model.layers.map(&:name)))
        log << "#{base}: #{signs.length} objekata, slobodnih trouglova #{others[:tris].length}, tekstova #{others[:texts].length}"
      rescue StandardError => ex
        log << "#{base}: GREŠKA #{ex.class}: #{ex.message} #{ex.backtrace.first(3).join(' | ')}"
      end
    end
    model.definitions.purge_unused
    File.write(File.join(OUT, 'gotovo.txt'), log.join("\n"))
  rescue StandardError => ex
    File.write(File.join(OUT, 'gotovo.txt'), "GREŠKA #{ex.message}\n#{ex.backtrace.join("\n")}") rescue nil
  ensure
    File.delete(__FILE__) rescue nil
  end
end

UI.start_timer(4, false) { SdpZnakoviIzvoz.run }
